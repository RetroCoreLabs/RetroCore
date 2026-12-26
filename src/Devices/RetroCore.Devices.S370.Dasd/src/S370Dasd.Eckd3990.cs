//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// The extended count-key-data commands of the 3990: Define Extent, Locate Record, Locate
    /// Record Extended, Read Track, the command order inside a domain and the 3990 chaining rules.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> IBM's GA32-0099 was not found. The parameter lists, checks and domain
    /// rules are those of the Memorex 3890-2 Product Reference Manual 3890-2.01-00 ("Memorex"
    /// below), a 3990 compatible control unit: Define Extent pages 3-5 to 3-9, Locate Record
    /// pages 3-10 to 3-21, Read Track pages 3-60 and 3-61, the update and next-track writes pages
    /// 3-68 to 3-70. Extent crossing and sense: SVA reference (MP4005C) pages 27, 147-151.</para>
    /// <para><b>Locate Record Extended.</b> The SVA reference names the command (Table 2-2) without
    /// a parameter list. Its 20-byte list is reference behaviour, no IBM source found: bytes 0-15
    /// as Locate Record, Orient not valid, byte 17 the extended operation, bytes 18-19 the length
    /// of the extended parameter. Byte 43 of Read Device Characteristics (the longest extended
    /// parameter taken) is zero on a parallel channel, so every extended operation, each of which
    /// needs a parameter, is an invalid argument here.</para>
    /// <para><b>Cache.</b> The subsystem cache is off line (see Sense Subsystem Status), so the
    /// cache bits of the global attributes byte are taken and change nothing.</para>
    /// </remarks>
    public sealed partial class S370Dasd
    {
        // Chain history: a command that gives cylinder and head came (Memorex "Chaining
        // Requirements" of every read, search, Set Sector and Space Count).
        private bool _seenSeek;

        // The command executed before this one in the chain (0 = none).
        private byte _previousCode;

        // Locate Record domain, 3990 forms.
        private int _lrOrientation;
        private bool _lrReadCountSuffix;

        // Index orientation is established: the next command that searches for index is there.
        private bool _atLocateIndex;

        // Locate Record operation codes of the 3990 (byte 0 bits 2-7, Memorex Figure 3-1) that
        // the 3880 does not have.
        private const int LocateReadTracks = 0x0C;
        private const int LocateRead = 0x16;

        // Orientation, byte 0 bits 0-1 (Memorex Figure 3-1).
        private const int OrientCount = 0;
        private const int OrientHomeAddress = 1;
        private const int OrientData = 2;
        private const int OrientIndex = 3;

        // Sense byte 7 messages of format 0 (SVA reference page 164).
        private const int MessageNotPermitted = 0x05;
        private const int MessageStateConflict = 0x0F;

        // Memorex page 3-8: a block size of zero means the longest record, 8 bytes of count plus
        // the maximum record zero length (Read Device Characteristics bytes 44-45, DFEE).
        private const int MaximumBlockSize = 0xDFEE + 8;

        private bool Is3990 => _profile.ControlUnit == S370DasdControlUnit.Ibm3990;

        /// <summary>Gets the file mask's access authorization, bits 5-6 (Memorex Tables 3-3 and 3-6).</summary>
        private int AccessAuthorization => (_fileMask >> 1) & 3;

        /// <summary>
        /// The 3990 chaining rules that do not depend on the parameters. Returns false when the
        /// command may go on.
        /// </summary>
        /// <param name="code">The command code.</param>
        /// <param name="status">The unit check ending when the rule is broken.</param>
        /// <returns>True when <paramref name="status"/> is the answer.</returns>
        private bool Rejected3990(byte code, out S370UnitStatus status)
        {
            status = S370UnitStatus.None;
            byte plain = HasMultitrackForm((byte)(code & 0x7F)) ? (byte)(code & 0x7F) : code;
            if (!_seenSeek && NeedsSeekBefore(plain))
            {
                // Memorex, for example page 3-25 (Space Count): "If this command is not preceded in
                // the command chain by a Seek, Seek Cylinder, Locate Record, Read IPL, or
                // Recalibrate, the command is rejected with Unit Check ending status ... Command
                // Reject with Format 0, Message 2"; the same for reads, searches and Set Sector.
                // Page 3-24: Seek Head needs "a command that establishes cylinder orientation".
                status = Check(SenseCommandReject, 0, MessageInvalidSequence);
                return true;
            }

            if (code == S370DasdCommand.ReadTrack && !InDataDomain())
            {
                // Memorex page 3-60: only in a domain that specifies Read Track.
                status = Check(SenseCommandReject, 0, MessageInvalidSequence);
                return true;
            }

            return false;
        }

        private static bool NeedsSeekBefore(byte plain)
        {
            switch (plain)
            {
                case S370DasdCommand.SetSector:
                case S370DasdCommand.SpaceCount:
                case S370DasdCommand.ReadMultipleCkd:
                case S370DasdCommand.SeekHead:
                case S370DasdCommand.ReadSpecialHomeAddress:
                case S370DasdCommand.WriteSpecialHomeAddress:
                    return true;
                default:
                    return HasMultitrackForm(plain);
            }
        }

        // ---------------------------------------------------------------- Define Extent (3990)

        private S370UnitStatus DoDefineExtent3990(IS370DataPath data)
        {
            Span<byte> p = stackalloc byte[16];
            p.Clear();
            int n = Take(data, p);
            if (n < 16) return Check(SenseCommandReject, 0, MessageCountShort);

            // Memorex page 3-8: byte 1 bits 0-1 must be 11 (ECKD) and bit 2 (CKD conversion) zero;
            // page 3-6: mask bit 2 zero; page 3-9: bytes 4-5 and 6 zero, byte 7 not looked at.
            // The operation mode and fast write bits (byte 1 bits 3-7) are taken as they come: the
            // IBM 3990-3 defines them (SVA reference), the cache they speak of is off line.
            byte mask = p[0];
            if ((p[1] & 0xE0) != 0xC0 || (mask & 0x20) != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            int blockSize = (p[2] << 8) | p[3];
            if (blockSize > MaximumBlockSize || p[4] != 0 || p[5] != 0 || p[6] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            int bc = (p[8] << 8) | p[9];
            int bh = (p[10] << 8) | p[11];
            int ec = (p[12] << 8) | p[13];
            int eh = (p[14] << 8) | p[15];

            // Page 3-9: valid track addresses, the end not before the beginning. With diagnostic
            // authorization (bits 5-6 = 10) they must be diagnostic tracks, which a volume image
            // does not hold.
            bool diagnostic = (mask & 0x06) == 0x04;
            if (diagnostic || !ValidTrack(bc, bh) || !ValidTrack(ec, eh) || ec < bc || (ec == bc && eh < bh))
            {
                return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            _fileMask = (byte)(mask & 0xDF);
            _fileMaskSet = true;
            _blockSize = blockSize == 0 ? MaximumBlockSize : blockSize;
            _extentDefined = true;
            _extentBeginCylinder = bc;
            _extentBeginHead = bh;
            _extentEndCylinder = ec;
            _extentEndHead = eh;
            _indexCount = 0;
            _orient = Orientation.Lost;
            return CeDe;
        }

        // ---------------------------------------------------------------- Locate Record (3990)

        private S370UnitStatus DoLocateRecord3990(bool extended, IS370DataPath data, ref long t)
        {
            int size = extended ? 20 : 16;
            Span<byte> p = stackalloc byte[20];
            p.Clear();
            int n = Take(data, p.Slice(0, size));
            if (n < size) return Check(SenseCommandReject, 0, MessageCountShort);

            // Memorex page 3-10: byte 0 bits 2-7 are checked first, then bytes 0 to 15 in order.
            int op = p[0] & 0x3F;
            int orientation = p[0] >> 6;
            bool suffix = (p[1] & 0x01) != 0;
            bool lengthGiven = (p[1] & 0x80) != 0;
            int length = (p[14] << 8) | p[15];
            if (!ValidOperation(op, orientation) || (extended && op == LocateOrient)) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if ((p[1] & 0x7E) != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Page 3-10: the Read Count suffix only with Write Data and Read; page 3-20: not with
            // index or home address orientation; page 3-12: the count must then be greater than 1.
            if (suffix && ((op != LocateWriteData && op != LocateRead) || orientation == OrientIndex || orientation == OrientHomeAddress)) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (p[2] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (op == LocateOrient ? p[3] != 0 : p[3] < (suffix ? 2 : 1)) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            int cylinder = (p[4] << 8) | p[5];
            int head = (p[6] << 8) | p[7];
            if (!ValidTrack(cylinder, head)) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (!InExtent(cylinder, head))
            {
                // Page 3-12: file protected; SVA reference page 152: sense byte 3 holds the
                // records remaining to be processed.
                S370UnitStatus outside = Check(0, SenseFileProtected, 0);
                _sense[3] = p[3];
                return outside;
            }

            // Pages 3-16, 3-18, 3-20: index and home address orientation and Write Track start at
            // sector zero, byte 13 is not used.
            bool sectorUsed = orientation != OrientIndex && orientation != OrientHomeAddress && op != LocateWriteTrack;
            int sector = p[13];
            if (sectorUsed && sector != 0xFF && sector >= _profile.Sectors) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Page 3-13: the length is there when byte 1 bit 0 says so, and not above the block size
            // (no Define Extent, after Read IPL: the longest record).
            int blockSize = _extentDefined ? _blockSize : MaximumBlockSize;
            if (lengthGiven ? length == 0 || length > blockSize : length != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (op == LocateOrient && lengthGiven) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (extended && (p[17] != 0 || p[18] != 0 || p[19] != 0)) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // What the file mask allows: page 3-16 (Write Data), page 3-17 (Format Write), page
            // 3-18 (Write Track).
            int write = _fileMask >> 6;
            if (op == LocateWriteData && write == 1) return Check(SenseCommandReject, 0, MessageInvalidSequence);
            if (op == LocateWriteTrack && (write == 1 || write == 2)) return Check(SenseCommandReject, 0, MessageInvalidSequence);
            if (op == LocateFormatWrite)
            {
                if (orientation == OrientCount && (write == 1 || write == 2)) return Check(SenseCommandReject, 0, MessageInvalidSequence);
                if (orientation != OrientCount && write != 3) return Check(SenseCommandReject, 0, MessageInvalidArgument);
                if (orientation == OrientIndex && (AccessAuthorization & 1) == 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            bool writes = op == LocateWriteData || op == LocateFormatWrite || op == LocateWriteTrack;
            if (writes && WritesInhibited(out S370UnitStatus inhibited)) return inhibited;

            // Page 3-10: channel end after the parameters, device end when positioned. One ending
            // carries both, as on the 3880 (the channel chains only after device end).
            _deferredCylinder = -1;
            MoveTo(cylinder, ref t);
            SelectTrack(cylinder, head);
            if (!sectorUsed) t = CellTime(t, 0);
            else if (sector != 0xFF) t = CellTime(t, _profile.SectorCell(sector));

            _orient = Orientation.Lost;
            _indexCount = 0;
            _lrLength = lengthGiven ? length : blockSize;
            _lrOp = op;
            _lrTotal = p[3];
            _lrRemaining = p[3];
            _lrLastCode = 0;
            _lrOrientation = orientation;
            _lrPrevious = orientation == OrientData;
            _lrHomeAddress = orientation == OrientHomeAddress;
            _lrReadCountSuffix = suffix;
            p.Slice(8, 5).CopyTo(_lrArgument);
            _lrSearchPending = true;
            return CeDe;
        }

        /// <summary>The operation and orientation pairs Memorex Figure 3-1 and section 3.3.2 allow.</summary>
        private static bool ValidOperation(int op, int orientation)
        {
            switch (op)
            {
                case LocateOrient:
                case LocateReadData:
                    return orientation != OrientIndex;
                case LocateWriteData:
                    return orientation == OrientCount || orientation == OrientData;
                case LocateFormatWrite:
                    return orientation != OrientData;
                case LocateWriteTrack:
                    return orientation == OrientCount;
                case LocateReadTracks:
                    return orientation == OrientCount || orientation == OrientHomeAddress;
                case LocateRead:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The command sequence each operation allows on a 3990 (Memorex pages 3-14 to 3-21).</summary>
        private bool ConformsToDomain3990(byte code)
        {
            const byte ReadCountMultitrack = S370DasdCommand.ReadCount | S370DasdCommand.Multitrack;
            bool first = _lrLastCode == 0;
            bool suffixNow = _lrReadCountSuffix && _lrRemaining == 1;
            switch (_lrOp)
            {
                case LocateWriteData:
                    // Pages 3-14, 3-15: one write may be Write Data or Write Key and Data (count
                    // orientation); more are all Write Update Data or all Write Update Key and Data.
                    if (suffixNow) return code == ReadCountMultitrack;
                    if (!first) return code == _lrLastCode && (code == S370DasdCommand.WriteUpdateData || code == S370DasdCommand.WriteUpdateKeyAndData);
                    if (code == S370DasdCommand.WriteUpdateData || code == S370DasdCommand.WriteUpdateKeyAndData) return true;
                    return _lrOrientation == OrientCount && _lrTotal == (_lrReadCountSuffix ? 2 : 1) && (code == S370DasdCommand.WriteData || code == S370DasdCommand.WriteKeyAndData);

                case LocateFormatWrite:
                    // Pages 3-16, 3-17.
                    if (first)
                    {
                        if (_lrOrientation == OrientIndex) return code == S370DasdCommand.WriteSpecialHomeAddress;
                        if (_lrOrientation == OrientHomeAddress) return code == S370DasdCommand.WriteHomeAddress || code == S370DasdCommand.WriteRecord0;
                        return code == S370DasdCommand.WriteCkd;
                    }

                    if (_lrLastCode == S370DasdCommand.WriteSpecialHomeAddress || _lrLastCode == S370DasdCommand.WriteHomeAddress) return code == S370DasdCommand.WriteRecord0;
                    if (_lrLastCode == S370DasdCommand.WriteRecord0) return code == S370DasdCommand.WriteCkd;
                    return code == S370DasdCommand.WriteCkd || code == S370DasdCommand.WriteCkdNextTrack;

                case LocateReadData:
                    // Page 3-18: read commands except Read Multiple CKD, Read Track, Diagnostic
                    // Read Home Address and Read IPL.
                    return IsOrdinaryRead((byte)(code & 0x7F));

                case LocateWriteTrack:
                    // Pages 3-18, 3-19: Write Data, then Write CKDs, the last may be Erase.
                    if (first) return code == S370DasdCommand.WriteData;
                    return code == S370DasdCommand.WriteCkd || (code == S370DasdCommand.Erase && _lrRemaining == 1);

                case LocateReadTracks:
                    return code == S370DasdCommand.ReadTrack;

                default:
                    // Read (16), pages 3-20, 3-21.
                    if (suffixNow) return code == ReadCountMultitrack;
                    if (first)
                    {
                        switch (_lrOrientation)
                        {
                            case OrientIndex: return code == S370DasdCommand.ReadSpecialHomeAddress || code == S370DasdCommand.ReadHomeAddress;
                            case OrientHomeAddress: return code == S370DasdCommand.ReadRecord0;
                            case OrientCount: return code == (S370DasdCommand.ReadData | S370DasdCommand.Multitrack) || code == (S370DasdCommand.ReadKeyAndData | S370DasdCommand.Multitrack);
                        }
                    }
                    else if (_lrLastCode == S370DasdCommand.ReadHomeAddress || _lrLastCode == S370DasdCommand.ReadSpecialHomeAddress)
                    {
                        return code == S370DasdCommand.ReadRecord0;
                    }

                    return code == ReadCountMultitrack
                        || code == (S370DasdCommand.ReadData | S370DasdCommand.Multitrack)
                        || code == (S370DasdCommand.ReadKeyAndData | S370DasdCommand.Multitrack)
                        || code == (S370DasdCommand.ReadCkd | S370DasdCommand.Multitrack);
            }
        }

        private static bool IsOrdinaryRead(byte plain)
        {
            switch (plain)
            {
                case S370DasdCommand.ReadHomeAddress:
                case S370DasdCommand.ReadCount:
                case S370DasdCommand.ReadRecord0:
                case S370DasdCommand.ReadData:
                case S370DasdCommand.ReadKeyAndData:
                case S370DasdCommand.ReadCkd:
                    return true;
                default:
                    return false;
            }
        }

        // ---------------------------------------------------------------- Read Track

        /// <summary>Read Track (Memorex pages 3-60, 3-61): every record of the track, then a count of eight FF bytes.</summary>
        private S370UnitStatus DoReadTrack(IS370DataPath data, ref long t)
        {
            int k;
            S370DasdTrack track = Track();
            if (_lrRemaining == _lrTotal)
            {
                // The first one starts with the first count after the orientation.
                k = _orient == Orientation.HomeAddress ? 0 : _orientRecord + 1;
            }
            else
            {
                t = CellTime(t, 0);
                if (!NextTrackInExtent(ref t, out S370UnitStatus error)) return error;
                track = Track();
                k = 0;
            }

            if (k == 0 && track.Count == 0)
            {
                _lrOp = LocateNone;
                return Check(0, SenseNoRecordFound, 0);
            }

            bool more = true;
            Span<byte> count = stackalloc byte[8];
            while (k < track.Count && more)
            {
                t = CellTime(t, track.StartCell(k));
                CkdRecord r = track.Record(k);
                track.CopyCount(k, count);
                more = Put(data, count) && Put(data, track.Image.AsSpan(r.KeyOffset, r.Count.KeyLength + r.Count.DataLength));
                CountBytes(r.Count.KeyLength + r.Count.DataLength);
                t = CellTime(t, track.DataEndCell(k));
                _lastRecordCell = track.StartCell(k);
                k++;
            }

            if (more)
            {
                count.Fill(0xFF);
                Put(data, count);
            }

            SetOrient(Orientation.Data, k - 1);
            _indexCount = 0;
            DomainRecordDone();
            return CeDe;
        }
    }
}
