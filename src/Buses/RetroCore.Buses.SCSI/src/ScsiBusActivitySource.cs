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

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A SCSI bus's one trace: the bus activity window's source and the recorder the
    /// <c>bus.*</c> commands and the MCP tools use. Every control-signal edge, and every byte
    /// handed over on the REQ/ACK handshake, with the bus phase.
    /// </summary>
    /// <remarks>
    /// <para>For the window: one position per bus phase (the low three control bits, DATA OUT
    /// through MESSAGE IN), a <see cref="BusActivityKind.Control"/> sample on every control edge
    /// and a <see cref="BusActivityKind.Data"/> sample for each byte handed over.</para>
    /// <para>For the trace, each record has Address = the phase (0-7), and:
    /// a control edge has Kind = <see cref="BusActivityKind.Control"/>, Value = the control lines
    /// after the edge (<see cref="SCSIControl"/> bits) and Member = the byte on the data lines at
    /// that moment, which during selection holds the initiator's and the target's id bits;
    /// a byte has Kind = <see cref="BusActivityKind.Data"/>, Value = the byte and Member =
    /// (the byte's place in its phase &lt;&lt; 4) | the target's id, 15 when the target is not known.</para>
    /// <para>The target: the bus does not say which device drives a line, so the trace works it out
    /// from what is on the data lines. In arbitration (BSY without SEL) one id bit is the
    /// arbitrating device; at selection (SEL without BSY) the data lines hold that id and the
    /// target's. A selection with one id bit and no arbitration (SCSI-1) names the target alone.
    /// In a reselection (SEL with I/O) the arbitrating device is the target. Anything else (two
    /// devices arbitrating, no arbitration and two ids) leaves the target unknown, and a
    /// <c>target:</c> filter then leaves those records out. Edges before the selection belong to
    /// no target yet.</para>
    /// <para>A byte is counted on the ACK rising edge while REQ is asserted, which is when DATA is
    /// valid for both target-driven (IN) and initiator-driven (OUT) phases; the same rule the
    /// sniffer uses.</para>
    /// <para>Built on the bus's shareable <see cref="SCSIBus.OnBusActivity"/> event, joined only
    /// while the trace records or a window watches (<see cref="TracedBusActivitySourceBase"/>).
    /// The first byte of a COMMAND phase is named when the trace is read (the SCSI-2 operation
    /// codes, X3.131-1994), and so are the first STATUS and MESSAGE bytes.</para>
    /// <para>When a COMMAND phase ends, one record of kind <see cref="BusActivityKind.Command"/>
    /// follows its bytes: Address = 2 (COMMAND), Value = the bytes handed over | the target's id
    /// &lt;&lt; 16, Member = the block's number in this source's store of kept blocks. The block's
    /// bytes are kept raw (the last <see cref="KeptBlocks"/> blocks) and read as the logical unit,
    /// block address and length only when the trace is read (<see cref="ScsiCommandBlockWords"/>).</para>
    /// </remarks>
    public sealed class ScsiBusActivitySource : TracedBusActivitySourceBase
    {
        /// <summary>Phases are the low three control bits.</summary>
        private const int PhaseCount = 8;

        private const int KindControl = 1;
        private const int KindData = 2;
        private const int KindCommand = 4;

        /// <summary>How many command blocks are kept for the trace to read; a power of two.</summary>
        private const int KeptBlocks = 65536;

        /// <summary>The bytes of a command block that are kept; SCSI-2 blocks are at most 12.</summary>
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
        private int _nextBlockNumber = 1;

        /// <summary>Member's target field when the target is not known.</summary>
        private const int UnknownTarget = 15;

        /// <summary>Build the source over a bus.</summary>
        /// <param name="name">Picker name, normally "SCSI".</param>
        /// <param name="bus">The bus.</param>
        public ScsiBusActivitySource(string name, SCSIBus bus)
            : base(name, "Phase", PhaseCount, BusActivityKind.Control | BusActivityKind.Data, ringCapacity: 4096)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnEdge;
        }

        /// <inheritdoc/>
        public override string FilterHelp =>
            "kind:control,data,command (control = every signal edge, data = the bytes handed over, command = each command block read as block address and length)  " +
            "phase:data-out,data-in,command,status,msg-out,msg-in (or 0-7)  target:0-7 (the selected device). Example: kind:data phase:command target:0";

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
            _bus.OnBusActivity += _handler;
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.OnBusActivity -= _handler;
        }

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

        /// <summary>One control edge. Emulation thread.</summary>
        /// <param name="previous">Control state before.</param>
        /// <param name="current">Control state after.</param>
        /// <param name="data">The data byte on the bus.</param>
        private void OnEdge(SCSIControl previous, SCSIControl current, byte data)
        {
            // Bitwise, never HasFlag: this runs on every edge.
            uint phase = (uint)current & 7u;
            bool ackRose = ((uint)previous & (uint)SCSIControl.S_ACK) == 0 && ((uint)current & (uint)SCSIControl.S_ACK) != 0;
            bool reqHeld = ((uint)current & (uint)SCSIControl.S_REQ) != 0;
            bool isByte = ackRose && reqHeld;
            if (_blockCount > 0 && phase != 2u)
            {
                // The COMMAND phase has ended (another phase, or the bus went free).
                EndBlock();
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
            if (IsTracing && targetPasses && (_phaseMask & (1 << (int)phase)) != 0)
            {
                if ((_kindMask & KindControl) != 0)
                {
                    Record(phase, (uint)current, BusActivityKind.Control, data);
                }
                if (isByte && (_kindMask & KindData) != 0)
                {
                    Record(phase, data, BusActivityKind.Data, (index << 4) | _target);
                }
            }

            Show(phase, BusActivityKind.Control, (uint)current);
            if (isByte)
            {
                Show(phase, BusActivityKind.Data, data);
            }
        }

        // Records the command block just carried, if the filter lets it through, and starts afresh.
        private void EndBlock()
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
            Record(2u, (uint)count | ((uint)_target << 16), BusActivityKind.Command, number);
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
            bool bsy = (lines & (uint)SCSIControl.S_BSY) != 0;
            bool sel = (lines & (uint)SCSIControl.S_SEL) != 0;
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
            if ((lines & (uint)SCSIControl.S_INP) != 0)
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

        // SCSI-2 operation codes, checked against table D.2 of the SCSI-2 draft X3T9.2/375R revision 10L
        // (the text approved as X3.131-1994): the common direct-access, sequential and CD-ROM ones.
        // Where two device types give one code different names, both are shown (01h REZERO UNIT on
        // a disk, REWIND on a tape; 16h/17h RESERVE UNIT and RELEASE UNIT on a tape; 1Bh LOAD
        // UNLOAD on a tape; 2Bh LOCATE on a tape). 1Bh is "STOP START UNIT" in table D.2 but
        // "START STOP UNIT" in section 9.2.17 and table 141; the section's name is used.
        private static string CommandName(byte code)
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
        private static string StatusName(byte status)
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
        private static string MessageName(byte message)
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

        // The id bit a filter word names.
        private static int TargetBits(string word)
        {
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < 8)
            {
                return 1 << n;
            }
            return 0;
        }

        // "BSY SEL REQ", or "none" when every line is released.
        private static string LineNames(uint lines)
        {
            if ((lines & (uint)SCSIControl.S_ALL) == 0)
            {
                return "none";
            }
            StringBuilder sb = new StringBuilder(40);
            Append(sb, lines, SCSIControl.S_RST, "RST");
            Append(sb, lines, SCSIControl.S_BSY, "BSY");
            Append(sb, lines, SCSIControl.S_SEL, "SEL");
            Append(sb, lines, SCSIControl.S_ATN, "ATN");
            Append(sb, lines, SCSIControl.S_REQ, "REQ");
            Append(sb, lines, SCSIControl.S_ACK, "ACK");
            Append(sb, lines, SCSIControl.S_MSG, "MSG");
            Append(sb, lines, SCSIControl.S_CTL, "C/D");
            Append(sb, lines, SCSIControl.S_INP, "I/O");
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
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < PhaseCount)
            {
                return 1 << n;
            }
            return 0;
        }

        /// <summary>The kept command blocks: their bytes, how many bytes each phase carried, and which block a slot holds (0 while it is being written).</summary>
        private sealed class KeptBlockStore
        {
            /// <summary>The bytes, <see cref="BlockBytes"/> per slot.</summary>
            public readonly byte[] Bytes = new byte[KeptBlocks * BlockBytes];

            /// <summary>The bytes the phase carried, per slot.</summary>
            public readonly int[] Count = new int[KeptBlocks];

            /// <summary>The block number a slot holds.</summary>
            public readonly int[] Number = new int[KeptBlocks];
        }
    }
}
