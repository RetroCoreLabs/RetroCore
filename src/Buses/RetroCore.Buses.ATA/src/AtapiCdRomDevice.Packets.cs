//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    // The packet commands of SFF-8020i rev 2.6 section 10.8. Every mandatory command of
    // Table 37 is here; the optional ones end in the default arm of ExecutePacket.
    public sealed partial class AtapiCdRomDevice
    {
        // Packet command operation codes (SFF-8020i rev 2.6 Table 37).
        private const byte OpTestUnitReady = 0x00;
        private const byte OpRequestSense = 0x03;
        private const byte OpInquiry = 0x12;
        private const byte OpStartStopUnit = 0x1B;
        private const byte OpPreventAllow = 0x1E;
        private const byte OpReadCapacity = 0x25;
        private const byte OpRead10 = 0x28;
        private const byte OpSeek = 0x2B;
        private const byte OpReadSubChannel = 0x42;
        private const byte OpReadToc = 0x43;
        private const byte OpReadHeader = 0x44;
        private const byte OpStopPlayScan = 0x4E;
        private const byte OpModeSelect10 = 0x55;
        private const byte OpModeSense10 = 0x5A;
        private const byte OpRead12 = 0xA8;
        private const byte OpReadCdMsf = 0xB9;
        private const byte OpSetCdSpeed = 0xBB;
        private const byte OpMechanismStatus = 0xBD;
        private const byte OpReadCd = 0xBE;

        // The lead-out "track" number (SFF-8020i rev 2.6 section 10.8.19).
        private const byte LeadOutTrack = 0xAA;

        private void ExecutePacket()
        {
            _busy = false;
            byte op = _packet[0];

            // SFF-8020i rev 2.6 section 10.8.20: the sense data describe the last command.
            // Every command but REQUEST SENSE starts with none.
            if (op != OpRequestSense)
            {
                ClearSense();
            }

            // SFF-8020i rev 2.6 section 10.6: a pending unit attention is reported, as CHECK
            // CONDITION, to the first command that is neither INQUIRY nor REQUEST SENSE; that
            // command is not run, and the unit attention is then cleared. The drive holds one
            // condition at most (see PostUnitAttention), so the next command runs.
            if (op != OpInquiry && op != OpRequestSense && _unitAttentionAsc != 0)
            {
                byte uaAsc = _unitAttentionAsc;
                _unitAttentionAsc = 0;
                CheckCondition(SenseUnitAttention, uaAsc, 0x00);
                return;
            }

            switch (op)
            {
                case OpTestUnitReady:
                    RunTestUnitReady();
                    break;
                case OpRequestSense:
                    RunRequestSense();
                    break;
                case OpInquiry:
                    RunInquiry();
                    break;
                case OpStartStopUnit:
                    RunStartStopUnit();
                    break;
                case OpPreventAllow:
                    RunPreventAllow();
                    break;
                case OpReadCapacity:
                    RunReadCapacity();
                    break;
                case OpRead10:
                    RunRead(Be32(2), (uint)Be16(7));
                    break;
                case OpRead12:
                    RunRead(Be32(2), Be32(6));
                    break;
                case OpSeek:
                    RunSeek();
                    break;
                case OpReadSubChannel:
                    RunReadSubChannel();
                    break;
                case OpReadToc:
                    RunReadToc();
                    break;
                case OpReadHeader:
                    RunReadHeader();
                    break;
                case OpStopPlayScan:
                    RunStopPlayScan();
                    break;
                case OpModeSelect10:
                    RunModeSelect();
                    break;
                case OpModeSense10:
                    RunModeSense();
                    break;
                case OpReadCd:
                    RunReadCd();
                    break;
                case OpReadCdMsf:
                    RunReadCdMsf();
                    break;
                case OpMechanismStatus:
                    RunMechanismStatus();
                    break;
                case OpSetCdSpeed:
                    RunSetCdSpeed();
                    break;
                default:
                    // The optional commands of SFF-8020i rev 2.6 Table 37 that this drive does
                    // not have (PLAY AUDIO 45h, PLAY AUDIO MSF 47h, PAUSE/RESUME 4Bh, SCAN BAh,
                    // LOAD/UNLOAD CD A6h, PLAY CD BCh) and every unknown code.
                    // SFF-8020i rev 2.6 section 8.6 ("Sensing Support for CD-Audio Commands")
                    // has a host find out about audio support from exactly this answer.
                    CheckCondition(SenseIllegalRequest, AscInvalidCommandOperationCode, 0x00);
                    break;
            }
        }

        // A command that needs the disc: CHECK CONDITION NOT READY / MEDIUM NOT PRESENT when
        // there is none (SFF-8020i rev 2.6 section 8.5 and Table 26).
        private bool RequireDisc()
        {
            if (_medium == null)
            {
                CheckCondition(SenseNotReady, AscMediumNotPresent, 0x00);
                return false;
            }
            return true;
        }

        // SFF-8020i rev 2.6 section 10.8.26.
        private void RunTestUnitReady()
        {
            // A stopped disc is still ready: "If the Device would accept an appropriate
            // medium-access command without returning CHECK CONDITION status, this command
            // shall return a GOOD status", and a media access on a stopped disc spins it up
            // without an error (section 8.5).
            if (!RequireDisc())
            {
                return;
            }
            CompletePacket();
        }

        // SFF-8020i rev 2.6 section 10.8.20, Table 137 (request sense standard data, 18 bytes).
        private void RunRequestSense()
        {
            byte key = _senseKey;
            byte asc = _asc;
            byte ascq = _ascq;
            bool infoValid = _senseInfoValid;
            uint info = _senseInfo;
            bool ili = _senseIli;
            if (key == 0 && asc == 0)
            {
                // No sense data from the last command: report a pending unit attention, and
                // clear it, the second way SFF-8020i rev 2.6 section 10.6 allows.
                if (_unitAttentionAsc != 0)
                {
                    key = SenseUnitAttention;
                    asc = _unitAttentionAsc;
                    ascq = 0;
                    _unitAttentionAsc = 0;
                }
            }
            ClearSense();

            Span<byte> d = _unit.AsSpan(0, 18);
            d.Clear();
            d[0] = (byte)(0x70 | (infoValid ? 0x80 : 0x00)); // Valid bit, error code 70h (current error)
            d[2] = (byte)(key | (ili ? 0x20 : 0x00));         // ILI (bit 5): READ of a block that is not Mode 1 / Form 1
            d[3] = (byte)(info >> 24);
            d[4] = (byte)(info >> 16);
            d[5] = (byte)(info >> 8);
            d[6] = (byte)info;
            d[7] = 10;                                        // additional sense length: bytes 8-17
            d[12] = asc;
            d[13] = ascq;
            SendResponse(18, _packet[4]);
        }

        // SFF-8020i rev 2.6 section 10.8.1, Table 39.
        private void RunInquiry()
        {
            Span<byte> d = _unit.AsSpan(0, 36);
            d.Clear();
            d[0] = 0x05;        // peripheral device type: CD-ROM device (Table 40)
            d[1] = 0x80;        // RMB: removable medium
            d[2] = 0x00;        // ISO, ECMA and ANSI versions: the ANSI version "must contain a zero"
            d[3] = 0x21;        // ATAPI version 2 ("must contain 02h"), response data format 1
            d[4] = 36 - 5;      // additional length: the bytes after this one
            PutAscii(d.Slice(8, 8), InquiryVendor);
            PutAscii(d.Slice(16, 16), InquiryProduct);
            PutAscii(d.Slice(32, 4), InquiryRevision);
            SendResponse(36, _packet[4]);
        }

        // SFF-8020i rev 2.6 section 10.8.25, Tables 155 and 156.
        private void RunStartStopUnit()
        {
            // The Immed bit (byte 1 bit 0) changes nothing here: every operation is done by
            // the time the command completes.
            bool loEj = (_packet[4] & 0x02) != 0;
            bool start = (_packet[4] & 0x01) != 0;
            if (loEj && !start)
            {
                // Eject: refused while the host has locked the disc in (Table 156).
                if (_preventRemoval)
                {
                    CheckCondition(SenseNotReady, AscMediaRemovalPrevented, 0x02);
                    return;
                }
                // "No Error and Tray is opened" with no disc; "Media Ejects" with one.
                RemoveDisc();
                CompletePacket();
                return;
            }
            if (loEj && start)
            {
                // Load: close the tray. With a disc in it this would also spin it up; the
                // only way a disc gets in is InsertMedium, which closes the tray itself.
                _trayOpen = false;
                CompletePacket();
                return;
            }
            if (!RequireDisc())
            {
                return;
            }
            // Start = 1: "Start the Disc and read the TOC". Start = 0: "Stop the Disc".
            _spinning = start;
            CompletePacket();
        }

        // SFF-8020i rev 2.6 section 10.8.11, Table 84: no error in any state, disc or not.
        private void RunPreventAllow()
        {
            _preventRemoval = (_packet[4] & 0x01) != 0;
            CompletePacket();
        }

        // SFF-8020i rev 2.6 section 10.8.14: the last logical block address and the block
        // length, 2048, both big-endian.
        private void RunReadCapacity()
        {
            if (!RequireDisc())
            {
                return;
            }
            Span<byte> d = _unit.AsSpan(0, 8);
            PutBe32(d, 0, _medium!.BlockCount - 1);
            PutBe32(d, 4, UserDataSize);
            SendResponse(8, 8);
        }

        // READ (10) and READ (12), SFF-8020i rev 2.6 sections 10.8.12 and 10.8.13.
        private void RunRead(uint lba, uint blocks)
        {
            if (!RequireDisc())
            {
                return;
            }
            if (blocks == 0)
            {
                // "A Transfer Length of zero indicates that no logical blocks shall be
                // transferred. This condition shall not be considered an error."
                CompletePacket();
                return;
            }
            if (!CheckRange(lba, blocks))
            {
                return;
            }
            // Section 10.8.12: only the 2048-byte user data of Mode 1 and Mode 2 Form 1 sectors
            // is read; section 8 (CD-ROM error reporting) stops the read at a pre-gap, a Mode 0
            // block, or a change of data mode. The blocks before the stop are sent.
            uint good = ScanUserDataRead(lba, blocks, out byte stopAsc, out bool stopIli);
            if (good == 0)
            {
                CheckCondition(SenseIllegalRequest, stopAsc, 0x00, true, lba, stopIli);
                return;
            }
            if (good < blocks)
            {
                EndTransferWithCheck(SenseIllegalRequest, stopAsc, stopIli, lba + good);
            }
            BeginSectorRead(lba, (long)good * UserDataSize, 0, 0);
        }

        // SFF-8020i rev 2.6 section 10.8.23, Table 150. The speed is in KB/s; FFFFh asks for the
        // fastest. A faster speed than the drive has is no error: the drive takes its fastest.
        private void RunSetCdSpeed()
        {
            if (!RequireDisc())
            {
                return;
            }
            int speed = Be16(2);
            if (speed < MinReadSpeed)
            {
                // "If the speed selected is less than 1x, then the drive shall reject the
                // command, and not change the speed." Not from the standard: the standard names
                // no ASC; INVALID FIELD IN COMMAND PACKET (Table 151) is chosen for this model.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }
            _readSpeed = speed > MaxReadSpeed ? MaxReadSpeed : speed;
            CompletePacket();
        }

        // LOGICAL BLOCK ADDRESS OUT OF RANGE when any block of the request is off the disc.
        // No data moves: the range is checked before the first block is sent. The sense
        // information field holds the first block address that is off the disc, and the
        // Valid bit is set (SFF-8020i rev 2.6 section 10.8.20: "Unless specified otherwise, this
        // field contains the unsigned logical block address associated with the sense key").
        private bool CheckRange(uint lba, uint blocks)
        {
            uint count = _medium!.BlockCount;
            if (lba >= count || (ulong)lba + blocks > count)
            {
                uint firstBad = lba > count ? lba : count;
                CheckCondition(SenseIllegalRequest, AscLbaOutOfRange, 0x00, true, firstBad);
                return false;
            }
            return true;
        }

        // SFF-8020i rev 2.6 section 10.8.22.
        private void RunSeek()
        {
            if (!RequireDisc())
            {
                return;
            }
            uint lba = Be32(2);
            if (lba >= _medium!.BlockCount)
            {
                CheckCondition(SenseIllegalRequest, AscLbaOutOfRange, 0x00, true, lba);
                return;
            }
            _spinning = true;
            _headLba = lba;
            // The seek is done when the command completes, so DSC is set at completion
            // (SFF-8020i rev 2.6 section 5.6).
            CompletePacket();
        }

        // SFF-8020i rev 2.6 section 10.8.24: no play or scan is ever running, so there is
        // nothing to stop; the command still needs the disc (Table 26).
        private void RunStopPlayScan()
        {
            if (!RequireDisc())
            {
                return;
            }
            CompletePacket();
        }

        // SFF-8020i rev 2.6 section 10.8.3, Tables 45 to 47. The drive is not a changer, so it
        // sends the 8-byte header only, with no slot tables.
        private void RunMechanismStatus()
        {
            int allocation = Be16(8);
            if (allocation == 0)
            {
                // "A parameter list length of zero indicates that no data shall be transferred."
                CompletePacket();
                return;
            }
            if (allocation < 8)
            {
                // "The ATAPI CD-ROM Drive shall terminate the command with CHECK CONDITION
                // status if the parameter list length results in the truncation of" the header,
                // ILLEGAL REQUEST / PARAMETER LIST LENGTH ERROR.
                CheckCondition(SenseIllegalRequest, AscParameterListLengthError, 0x00);
                return;
            }
            Span<byte> d = _unit.AsSpan(0, 8);
            d.Clear();
            // Byte 0: fault 0, changer state and current slot reserved (0) for a drive that is
            // not a changer. Byte 1: mechanism state 0 (idle: no play or scan); the door open
            // bit is reserved for a drive that is not a changer.
            d[2] = (byte)(_headLba >> 16); // current LBA: the last block read or sought
            d[3] = (byte)(_headLba >> 8);
            d[4] = (byte)_headLba;
            // Byte 5: number of slots 0. Bytes 6-7: length of slot tables 0.
            SendResponse(8, allocation);
        }

        // SFF-8020i rev 2.6 section 10.8.19, Tables 125 to 129; MMC-2 (T10/1228-D rev 0.2) for the Format field in byte 2.
        private void RunReadToc()
        {
            if (!RequireDisc())
            {
                return;
            }
            bool msf = (_packet[1] & 0x02) != 0;
            // The format is in byte 2 bits 3-0; when that is 0, the older place, byte 9 bits
            // 7-6, is used (SFF-8020i rev 2.6 Table 125 and the text after it: "When Format in Byte 2 is zero, then Byte 9 is used").
            int format = _packet[2] & 0x0F;
            if (format == 0)
            {
                format = _packet[9] >> 6;
            }
            int track = _packet[6];
            int allocation = Be16(7);
            uint leadOut = _medium!.BlockCount;
            CdTrack first = _tracks[0];
            CdTrack last = _tracks[_tracks.Length - 1];
            // The lead-out descriptor, and A1h and A2h of the full TOC, carry the control nibble
            // of the last track; A0h carries the first track's. Not from the standard: Table 131
            // shows only data control values (4/6) for these entries and names no rule for an
            // audio track; following the track each entry names is chosen for this model.
            byte leadOutAdrControl = AdrControl(last);
            Span<byte> d = _unit.AsSpan(0, 4 + (11 * (3 + 99)));
            d.Clear();
            int length;
            switch (format)
            {
                case 0:
                    // TOC: one descriptor per track from the starting track on, then the
                    // lead-out. A starting track past the last track, other than AAh, is
                    // invalid ("If the starting track field is not valid for the currently installed medium", INVALID
                    // FIELD IN COMMAND PACKET). A starting track before the first one lists
                    // every track.
                    if (track > last.Number && track != LeadOutTrack)
                    {
                        CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                        return;
                    }
                    d[2] = (byte)first.Number;
                    d[3] = (byte)last.Number;
                    length = 4;
                    if (track != LeadOutTrack)
                    {
                        for (int i = 0; i < _tracks.Length; i++)
                        {
                            CdTrack t = _tracks[i];
                            if (t.Number >= track)
                            {
                                PutTocDescriptor(d.Slice(length, 8), AdrControl(t), (byte)t.Number, t.StartLba, msf);
                                length += 8;
                            }
                        }
                    }
                    PutTocDescriptor(d.Slice(length, 8), leadOutAdrControl, LeadOutTrack, leadOut, msf);
                    length += 8;
                    break;
                case 1:
                    // Session information: first and last session 1, then the first track of
                    // the last session and where it starts.
                    d[2] = 1;
                    d[3] = 1;
                    PutTocDescriptor(d.Slice(4, 8), AdrControl(first), (byte)first.Number, first.StartLba, msf);
                    length = 12;
                    break;
                case 2:
                    // Full TOC (the Q sub-channel of the lead-in), always in MSF form. The
                    // track number field holds the session number.
                    if (track > 1)
                    {
                        CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                        return;
                    }
                    d[2] = 1;
                    d[3] = 1;
                    length = 4;
                    // A0h: first track number in PMIN, disc type in PSEC: 00h "CD-DA or CD-ROM
                    // with first track in Mode 1", 20h "CD-ROM XA disc with first track in
                    // Mode 2" (SFF-8020i rev 2.6 Table 131, Disc Type Byte).
                    PutFullTocEntry(d.Slice(length, 11), AdrControl(first), 0xA0, (byte)first.Number, DiscTypeByte(), 0x00);
                    length += 11;
                    // A1h: last track number in PMIN.
                    PutFullTocEntry(d.Slice(length, 11), leadOutAdrControl, 0xA1, (byte)last.Number, 0x00, 0x00);
                    length += 11;
                    // A2h: start of the lead-out.
                    FramesToMsf(leadOut + Lba0Frames, out byte lm, out byte ls, out byte lf);
                    PutFullTocEntry(d.Slice(length, 11), leadOutAdrControl, 0xA2, lm, ls, lf);
                    length += 11;
                    // One entry per track, at its INDEX 01.
                    for (int i = 0; i < _tracks.Length; i++)
                    {
                        CdTrack t = _tracks[i];
                        FramesToMsf(t.StartLba + Lba0Frames, out byte tm, out byte ts, out byte tf);
                        PutFullTocEntry(d.Slice(length, 11), AdrControl(t), (byte)t.Number, tm, ts, tf);
                        length += 11;
                    }
                    break;
                default:
                    // 11b is reserved in SFF-8020i rev 2.6 (text after Table 125); the higher MMC-2 formats (PMA, ATIP, CD-TEXT) need data an image does not hold.
                    CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                    return;
            }
            // TOC data length: the bytes after the length field itself.
            d[0] = (byte)((length - 2) >> 8);
            d[1] = (byte)(length - 2);
            SendResponse(length, allocation);
        }

        // SFF-8020i rev 2.6 section 10.8.17, Tables 108 and 109: the header of the block's sector.
        private void RunReadHeader()
        {
            if (!RequireDisc())
            {
                return;
            }
            bool msf = (_packet[1] & 0x02) != 0;
            uint lba = Be32(2);
            int allocation = Be16(7);
            if (lba >= _medium!.BlockCount)
            {
                CheckCondition(SenseIllegalRequest, AscLbaOutOfRange, 0x00, true, lba);
                return;
            }
            // "See the READ (10) command for exception handling": a block that is not in a data
            // track is ILLEGAL MODE FOR THIS TRACK, with ILI set.
            CdTrack track = _tracks[FindTrack(lba)];
            if (track.IsAudio)
            {
                CheckCondition(SenseIllegalRequest, AscIllegalModeForThisTrack, 0x00, true, lba, true);
                return;
            }
            Span<byte> d = _unit.AsSpan(0, 8);
            d.Clear();
            if (!track.HasRawSectors)
            {
                // An image of user data only holds no header: its blocks are Mode 1 (Table 110)
                // at their own address, as on a disc mastered from it.
                d[0] = 0x01;
                PutAddress(d.Slice(4, 4), lba, msf);
            }
            else
            {
                // The header of the sector itself (Figure 11): the data mode byte and the
                // block's absolute address, held in BCD minutes, seconds and frames.
                _medium.ReadRawSector(lba, _raw);
                d[0] = _raw[15];
                uint frames = (uint)((FromBcd(_raw[12]) * FramesPerMinute) + (FromBcd(_raw[13]) * FramesPerSecond) + FromBcd(_raw[14]));
                if (msf)
                {
                    FramesToMsf(frames, out d[5], out d[6], out d[7]);
                }
                else
                {
                    PutBe32(d, 4, frames - Lba0Frames);
                }
            }
            SendResponse(8, allocation);
        }

        // SFF-8020i rev 2.6 section 10.8.18.
        private void RunReadSubChannel()
        {
            if (!RequireDisc())
            {
                return;
            }
            bool msf = (_packet[1] & 0x02) != 0;
            bool subQ = (_packet[2] & 0x40) != 0;
            int format = _packet[3];
            int track = _packet[6];
            int allocation = Be16(7);

            Span<byte> d = _unit.AsSpan(0, 24);
            d.Clear();
            // Byte 1, audio status: 00h "Audio status byte not supported or not valid"
            // (Table 116): the drive plays no audio.
            if (!subQ)
            {
                // SubQ = 0: "When the sub Q bit is Zero, only the Sub-Channel data header is
                // returned", with a sub-channel data length of 0.
                SendResponse(4, allocation);
                return;
            }
            // The track number "is valid only when the sub-channel data format is 03h. If this
            // field is nonzero for all sub-channel data formats other than 03h the drive will
            // terminate the command with a check condition".
            if (format != 3 && track != 0)
            {
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }
            int length;
            switch (format)
            {
                case 1:
                    // CD-ROM current position (Table 115), at the last block read or sought:
                    // the track it is in, index 0 in the track's pre-gap and 1 after it, the
                    // absolute address, and the address counted from the track's INDEX 01.
                    CdTrack here = _tracks[FindTrack(_headLba)];
                    d[4] = 0x01;
                    d[5] = AdrControl(here);
                    d[6] = (byte)here.Number;
                    d[7] = (byte)(_headLba < here.StartLba ? 0 : 1);
                    PutAddress(d.Slice(8, 4), _headLba, msf);
                    int relative = (int)_headLba - (int)here.StartLba;
                    if (msf)
                    {
                        // Section 8 (CD-ROM model, the sub-channel): the track relative MSF
                        // value "decreases during the pre-gap area ... and increases for the
                        // rest of the track", and is "reported without change". The distance
                        // to INDEX 01 is sent. Not from the standard: whether the last pre-gap
                        // block reads 00:00:01 or 00:00:00 on a disc is not stated there;
                        // 00:00:01 (the distance in blocks) is chosen for this model.
                        FramesToMsf((uint)(relative < 0 ? -relative : relative), out byte rm, out byte rs, out byte rf);
                        d[13] = rm;
                        d[14] = rs;
                        d[15] = rf;
                    }
                    else
                    {
                        // "If the current block is in the pre-gap area of a track, this will be
                        // a negative value, expressed as a twos-complement number."
                        PutBe32(d, 12, (uint)relative);
                    }
                    length = 16;
                    break;
                case 2:
                    // Media catalogue number (Table 119). An image holds no Q sub-channel, so
                    // there is no catalogue number to report: MCVal = 0, "the Media Catalogue
                    // Number field is invalid".
                    d[4] = 0x02;
                    length = 24;
                    break;
                case 3:
                    // Track ISRC (Table 121). The track must be on the disc. No ISRC is held
                    // either: TCVal = 0.
                    int isrcTrack = TrackIndexOfNumber(track);
                    if (isrcTrack < 0)
                    {
                        CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                        return;
                    }
                    d[4] = 0x03;
                    // ADR 3 (ISRC) with the track's control nibble (Table 121).
                    d[5] = (byte)(0x30 | _tracks[isrcTrack].Control);
                    length = 24;
                    break;
                default:
                    // 00h and 04h-EFh are reserved (Table 114); this drive has no vendor formats.
                    CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                    return;
            }
            d[2] = (byte)((length - 4) >> 8);
            d[3] = (byte)(length - 4);
            SendResponse(length, allocation);
        }

        // SFF-8020i rev 2.6 section 10.8.15.
        private void RunReadCd()
        {
            if (!RequireDisc())
            {
                return;
            }
            uint lba = Be32(2);
            uint blocks = (uint)((_packet[6] << 16) | (_packet[7] << 8) | _packet[8]);
            ReadCdCommon(lba, blocks);
        }

        // SFF-8020i rev 2.6 section 10.8.16: start and end are absolute MSF addresses, the end
        // one not read ("A starting MSF address equal to an ending MSF address prevents a read
        // operation").
        private void RunReadCdMsf()
        {
            if (!RequireDisc())
            {
                return;
            }
            if (_packet[4] >= 60 || _packet[5] >= FramesPerSecond || _packet[7] >= 60 || _packet[8] >= FramesPerSecond)
            {
                // Not an MSF address. Not from the standard: the standard names no ASC for it;
                // INVALID FIELD IN COMMAND PACKET is chosen for this model.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }
            long start = ((long)_packet[3] * FramesPerMinute) + (_packet[4] * FramesPerSecond) + _packet[5] - Lba0Frames;
            long end = ((long)_packet[6] * FramesPerMinute) + (_packet[7] * FramesPerSecond) + _packet[8] - Lba0Frames;
            if (start > end)
            {
                // "If the starting MSF address is greater than the ending MSF address, the
                // command shall be terminated with CHECK CONDITION status. The sense key shall
                // be set to ILLEGAL REQUEST." Not from the standard: the standard names no ASC;
                // INVALID FIELD IN COMMAND PACKET is chosen for this model.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }
            if (start < 0)
            {
                // Before logical block 0, in the pre-gap of track 1, which an image does not hold.
                CheckCondition(SenseIllegalRequest, AscLbaOutOfRange, 0x00);
                return;
            }
            if (start == end)
            {
                // No read, and "This shall not be considered an error"; the other fields of
                // the packet are still checked.
                if (ValidateReadCdFields(out int _))
                {
                    CompletePacket();
                }
                return;
            }
            ReadCdCommon((uint)start, (uint)(end - start));
        }

        // The parts of READ CD and READ CD MSF after the address: the expected sector type,
        // the flag bits, the sub-channel selection, and the transfer.
        private void ReadCdCommon(uint lba, uint blocks)
        {
            if (!ValidateReadCdFields(out int extra))
            {
                return;
            }
            int flags = _packet[9] & 0xF8;
            if (flags == 0)
            {
                // "If all the flags are cleared, no data will be returned to the host and this
                // condition is not treated as an error."
                CompletePacket();
                return;
            }
            if (blocks == 0)
            {
                CompletePacket();
                return;
            }
            if (!CheckRange(lba, blocks))
            {
                return;
            }
            // Every block is checked against the Expected Sector Type (Table 94) and Table 99
            // before data moves, so the byte count of the whole transfer is known. A block that
            // fails ends the transfer there: the blocks before it are sent ("The Sector that does
            // not match will not be transferred to the Host"), then CHECK CONDITION.
            int expected = (_packet[1] >> 2) & 0x07;
            long total = ScanReadCd(lba, blocks, flags, expected, extra, out uint good, out byte stopAsc);
            if (good == 0)
            {
                CheckCondition(SenseIllegalRequest, stopAsc, 0x00, true, lba);
                return;
            }
            if (good < blocks)
            {
                EndTransferWithCheck(SenseIllegalRequest, stopAsc, false, lba + good);
            }
            BeginSectorRead(lba, total, flags, extra);
        }

        // Check the expected sector type (byte 1), flag bits (byte 9) and sub-channel data
        // selection (byte 10) of READ CD / READ CD MSF. On a bad field the command ends with
        // CHECK CONDITION and the result is false. `extra` is the number of error flag bytes
        // that follow the user data of each block.
        private bool ValidateReadCdFields(out int extra)
        {
            extra = 0;
            int expected = (_packet[1] >> 2) & 0x07;
            if (expected >= 6)
            {
                // 110b and 111b are reserved (Table 94).
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return false;
            }
            int flags = _packet[9];
            int errorFlags = (flags >> 1) & 0x03;
            if (errorFlags == 3)
            {
                // 11b is reserved (Table 96).
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return false;
            }
            // Which of the sync, header, user data and EDC / ECC fields may be asked for depends
            // on each sector (Table 99); ScanReadCd checks that.
            if ((flags & 0xF8) == 0 && errorFlags != 0)
            {
                // Error flags with no other field: not a row of Table 99, so illegal.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return false;
            }
            if ((_packet[10] & 0x07) != 0)
            {
                // Sub-channel data is optional (Table 97) and an image holds none.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return false;
            }
            if (errorFlags == 1)
            {
                extra = C2Bytes;
            }
            else if (errorFlags == 2)
            {
                extra = C2AndBlockErrorBytes;
            }
            return true;
        }

        // One TOC track descriptor (SFF-8020i rev 2.6 Tables 126 and 127): reserved, ADR / Control,
        // track number, reserved, then the start address in LBA or MSF form.
        private static void PutTocDescriptor(Span<byte> d, byte adrControl, byte track, uint lba, bool msf)
        {
            d[0] = 0;
            d[1] = adrControl;
            d[2] = track;
            d[3] = 0;
            PutAddress(d.Slice(4, 4), lba, msf);
        }

        // One Full TOC entry (SFF-8020i rev 2.6 Tables 128 and 129): session, ADR / Control, TNO 0,
        // POINT, the running time (MIN SEC FRAME, 0 in the lead-in), ZERO, PMIN PSEC PFRAME.
        private static void PutFullTocEntry(Span<byte> d, byte adrControl, byte point, byte pmin, byte psec, byte pframe)
        {
            d[0] = 1;
            d[1] = adrControl;
            d[2] = 0;
            d[3] = point;
            d[4] = 0;
            d[5] = 0;
            d[6] = 0;
            d[7] = 0;
            d[8] = pmin;
            d[9] = psec;
            d[10] = pframe;
        }

        // A CD-ROM address in LBA form (big-endian), or in MSF form (Table 27: reserved, M, S,
        // F as binary numbers) at the absolute time of the block, 150 frames after 00:00:00.
        private static void PutAddress(Span<byte> d, uint lba, bool msf)
        {
            if (msf)
            {
                FramesToMsf(lba + Lba0Frames, out byte m, out byte s, out byte f);
                d[0] = 0;
                d[1] = m;
                d[2] = s;
                d[3] = f;
            }
            else
            {
                PutBe32(d, 0, lba);
            }
        }

        private static void FramesToMsf(uint frames, out byte m, out byte s, out byte f)
        {
            m = (byte)(frames / FramesPerMinute);
            s = (byte)((frames / FramesPerSecond) % 60);
            f = (byte)(frames % FramesPerSecond);
        }

        private uint Be32(int at) =>
            (uint)((_packet[at] << 24) | (_packet[at + 1] << 16) | (_packet[at + 2] << 8) | _packet[at + 3]);

        private int Be16(int at) => (_packet[at] << 8) | _packet[at + 1];

        private static void PutBe32(Span<byte> d, int at, uint value)
        {
            d[at] = (byte)(value >> 24);
            d[at + 1] = (byte)(value >> 16);
            d[at + 2] = (byte)(value >> 8);
            d[at + 3] = (byte)value;
        }

        // An ASCII field padded with spaces (SFF-8020i rev 2.6 section 10.8.1: the
        // identification fields are left-aligned ASCII).
        private static void PutAscii(Span<byte> d, string text)
        {
            for (int i = 0; i < d.Length; i++)
            {
                d[i] = i < text.Length ? (byte)text[i] : (byte)' ';
            }
        }
    }
}
