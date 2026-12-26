//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    // MODE SENSE (10) and MODE SELECT (10) with the four mandatory pages of SFF-8020i rev 2.6
    // Table 56: 01h read error recovery, 0Dh CD-ROM parameters, 0Eh CD-ROM audio control and
    // 2Ah CD-ROM capabilities and mechanical status. Sections 10.8.4 to 10.8.6.
    public sealed partial class AtapiCdRomDevice
    {
        // The current values of the three pages the host may change, each held whole: page
        // code, page length, then the parameters (SFF-8020i rev 2.6 Table 57).
        private readonly byte[] _page01 = new byte[8];
        private readonly byte[] _page0D = new byte[8];
        private readonly byte[] _page0E = new byte[16];

        // ── Default values (SFF-8020i rev 2.6 section 10.8.5.3) ─────────────────

        // Page 01h (Table 65): error recovery parameter "Default 0"; read retry count 0.
        // Not from the standard: the retry count default is chosen for this model. An image
        // never gives a read error, so neither field changes what a read returns.
        private static readonly byte[] DefaultPage01 = { 0x01, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        // Page 0Dh (Table 63): inactivity time multiplier 0 ("Vendor-specific", Table 64),
        // S units per M unit "Default 60 (3Ch)", F units per S unit "Default 75 (4Bh)".
        private static readonly byte[] DefaultPage0D = { 0x0D, 0x06, 0x00, 0x00, 0x00, 0x3C, 0x00, 0x4B };

        // Page 0Eh (Table 60): Immed "Always 1", SOTC "Default 0"; logical blocks per second of
        // audio playback "Default 75"; port 0 and port 1 volume "Default FFh"; port 2 and port 3
        // volume "Default 00h". Not from the standard: the channel selection defaults (port 0
        // takes audio channel 0, port 1 takes audio channel 1, ports 2 and 3 muted) are chosen
        // for this model; Table 60 gives no default for them.
        private static readonly byte[] DefaultPage0E =
        {
            0x0E, 0x0E, 0x04, 0x00, 0x00, 0x00, 0x00, 0x4B,
            0x01, 0xFF, 0x02, 0xFF, 0x00, 0x00, 0x00, 0x00,
        };

        // ── Changeable masks (SFF-8020i rev 2.6 section 10.8.5.2) ───────────────
        // "the fields of the mode parameters that are changeable shall be set to all one bits";
        // the page code and page length bytes carry their own values (Table 53 note).

        // Page 01h: the error recovery parameter bits TB, RC, PER, DTE, DCR (Table 65) and the
        // read retry count.
        private static readonly byte[] ChangeablePage01 = { 0x01, 0x06, 0x37, 0xFF, 0x00, 0x00, 0x00, 0x00 };

        // Page 0Dh: the inactivity time multiplier only. The S/M and F/S ratios are fixed by the
        // CD format (60 and 75, Table 63 text).
        private static readonly byte[] ChangeablePage0D = { 0x0D, 0x06, 0x00, 0x0F, 0x00, 0x00, 0x00, 0x00 };

        // Page 0Eh: SOTC (Immed is "Always 1"), and the channel selection and volume of the two
        // mandatory output ports. Ports 2 and 3 are optional and not present. The playback rate
        // is not changeable: the drive plays no audio. Not from the standard: which optional
        // fields are changeable is chosen for this model.
        private static readonly byte[] ChangeablePage0E =
        {
            0x0E, 0x0E, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x0F, 0xFF, 0x0F, 0xFF, 0x00, 0x00, 0x00, 0x00,
        };

        // The error recovery parameter values of Table 66; "If the error recovery parameter is
        // set to any other value, the command shall be terminated with CHECK CONDITION status
        // ... INVALID FIELD IN PARAMETER LIST."
        private static readonly byte[] ValidErrorRecoveryValues =
        {
            0x00, 0x01, 0x04, 0x05, 0x06, 0x07, 0x10, 0x11, 0x14, 0x15,
            0x20, 0x21, 0x24, 0x25, 0x26, 0x27, 0x30, 0x31, 0x34, 0x35,
        };

        private const int ModeHeaderSize = 8;     // SFF-8020i rev 2.6 Table 58
        private const int Page2ASize = 20;        // page length 12h plus the 2 header bytes (Table 68)

        // SFF-8020i rev 2.6 section 10.8.5.
        private void RunModeSense()
        {
            // MODE SENSE never reports not ready (Table 26).
            int pc = _packet[2] >> 6;
            int page = _packet[2] & 0x3F;
            int allocation = Be16(7);
            if (pc == 3)
            {
                // Section 10.8.5.4: "If saved values are not implemented, the command shall be
                // terminated with CHECK CONDITION status, the sense key set to ILLEGAL REQUEST
                // and the additional sense code set to SAVING PARAMETERS NOT SUPPORTED."
                CheckCondition(SenseIllegalRequest, AscSavingParametersNotSupported, 0x00);
                return;
            }
            if (page != 0x01 && page != 0x0D && page != 0x0E && page != 0x2A && page != 0x3F)
            {
                // "If a Host Computer issues a MODE SENSE command with a page code value not
                // implemented ... INVALID FIELD IN COMMAND PACKET."
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }

            Span<byte> d = _unit.AsSpan();
            d.Slice(0, ModeHeaderSize).Clear();
            // "The mode parameter header shall return current values" (Table 53 note).
            d[2] = CurrentMediumType();
            int length = ModeHeaderSize;
            // Page code 3Fh: every page, "in ascending page code order".
            if (page == 0x01 || page == 0x3F)
            {
                length += CopyPage(d.Slice(length), pc, _page01, DefaultPage01, ChangeablePage01);
            }
            if (page == 0x0D || page == 0x3F)
            {
                length += CopyPage(d.Slice(length), pc, _page0D, DefaultPage0D, ChangeablePage0D);
            }
            if (page == 0x0E || page == 0x3F)
            {
                length += CopyPage(d.Slice(length), pc, _page0E, DefaultPage0E, ChangeablePage0E);
            }
            if (page == 0x2A || page == 0x3F)
            {
                BuildPage2A(d.Slice(length, Page2ASize), pc);
                length += Page2ASize;
            }
            // Mode data length: "the total byte count of all data following the mode data
            // length field" (Table 58 text). Not adjusted when the allocation length cuts the
            // data short.
            d[0] = (byte)((length - 2) >> 8);
            d[1] = (byte)(length - 2);
            SendResponse(length, allocation);
        }

        // SFF-8020i rev 2.6 section 10.8.4.
        private void RunModeSelect()
        {
            // MODE SELECT never reports not ready (Table 26). The PF bit (byte 1 bit 4) is
            // always 1 in Table 50 and is not checked.
            if ((_packet[1] & 0x01) != 0)
            {
                // SP = 1: "If the ATAPI CD-ROM Drive does not implement saved pages and the SP
                // bit is set to one ... INVALID FIELD IN COMMAND PACKET." Refused before any
                // data moves.
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInCommandPacket, 0x00);
                return;
            }
            int length = Be16(7);
            if (length == 0)
            {
                // "A parameter list length of zero indicates that no data shall be transferred.
                // This condition shall not be considered as an error."
                CompletePacket();
                return;
            }
            BeginDataOut(length);
        }

        // The parameter list has arrived. Every page is checked before any is changed:
        // "shall not change any mode parameters" when a check fails (section 10.8.4).
        private void FinishModeSelect()
        {
            ReadOnlySpan<byte> list = _outBuffer.AsSpan(0, _outLength);
            if (list.Length < ModeHeaderSize)
            {
                // "if the parameter list length results in the truncation of any mode
                // parameter header, or mode page ... PARAMETER LIST LENGTH ERROR."
                CheckCondition(SenseIllegalRequest, AscParameterListLengthError, 0x00);
                return;
            }
            // Header: the mode data length is reserved for MODE SELECT (Table 58 text). The
            // medium type is the one unreserved field; "an unsupported value" for it is an
            // error (section 10.8.4 condition 2). This drive takes 00h or its current value.
            byte mediumType = list[2];
            if (mediumType != 0x00 && mediumType != CurrentMediumType())
            {
                CheckCondition(SenseIllegalRequest, AscInvalidFieldInParameterList, 0x00);
                return;
            }

            // Pass 1: check.
            int pos = ModeHeaderSize;
            while (pos < list.Length)
            {
                if (pos + 2 > list.Length)
                {
                    CheckCondition(SenseIllegalRequest, AscParameterListLengthError, 0x00);
                    return;
                }
                int pageLength = list[pos + 1];
                if (pos + 2 + pageLength > list.Length)
                {
                    CheckCondition(SenseIllegalRequest, AscParameterListLengthError, 0x00);
                    return;
                }
                if (!CheckSelectPage(list.Slice(pos, 2 + pageLength)))
                {
                    CheckCondition(SenseIllegalRequest, AscInvalidFieldInParameterList, 0x00);
                    return;
                }
                pos += 2 + pageLength;
            }

            // Pass 2: apply. Only the changeable bits are taken; every other bit was checked to
            // equal its current value already.
            pos = ModeHeaderSize;
            while (pos < list.Length)
            {
                int pageLength = list[pos + 1];
                ReadOnlySpan<byte> page = list.Slice(pos, 2 + pageLength);
                byte[]? current = CurrentPage(page[0] & 0x3F);
                byte[]? mask = ChangeableMask(page[0] & 0x3F);
                if (current != null && mask != null)
                {
                    for (int i = 2; i < current.Length; i++)
                    {
                        current[i] = (byte)((current[i] & ~mask[i]) | (page[i] & mask[i]));
                    }
                }
                pos += 2 + pageLength;
            }
            CompletePacket();
        }

        // One page of a MODE SELECT parameter list: the page must be one this drive has, with
        // the page length MODE SENSE reports (section 10.8.6, Table 57 text); every field that
        // is not changeable must hold its current value (section 10.8.4 condition 1); and the
        // changeable fields must hold supported values (condition 4; no rounding is done).
        private bool CheckSelectPage(ReadOnlySpan<byte> page)
        {
            int code = page[0] & 0x3F; // bit 7 (PS) is reserved for MODE SELECT
            if (code == 0x2A)
            {
                // Page 2Ah holds no changeable field; it may be sent back unchanged.
                Span<byte> page2A = stackalloc byte[Page2ASize];
                BuildPage2A(page2A, 0);
                if (page.Length != Page2ASize)
                {
                    return false;
                }
                for (int i = 2; i < Page2ASize; i++)
                {
                    if (page[i] != page2A[i])
                    {
                        return false;
                    }
                }
                return true;
            }
            byte[]? current = CurrentPage(code);
            byte[]? mask = ChangeableMask(code);
            if (current == null || mask == null || page.Length != current.Length)
            {
                return false;
            }
            for (int i = 2; i < current.Length; i++)
            {
                if (((page[i] ^ current[i]) & ~mask[i] & 0xFF) != 0)
                {
                    return false;
                }
            }
            if (code == 0x01)
            {
                return IsValidErrorRecovery(page[2]);
            }
            if (code == 0x0E)
            {
                return IsValidChannelSelection(page[8] & 0x0F) && IsValidChannelSelection(page[10] & 0x0F);
            }
            return true;
        }

        // Copy one page in the form the Page Control field asks for: 0 current, 1 changeable,
        // 2 default (section 10.8.5). Returns the bytes written.
        private static int CopyPage(Span<byte> destination, int pc, byte[] current, byte[] defaults, byte[] changeable)
        {
            byte[] source = pc == 1 ? changeable : (pc == 2 ? defaults : current);
            source.AsSpan().CopyTo(destination);
            return source.Length;
        }

        // Page 2Ah, CD-ROM capabilities and mechanical status (Table 68). Read-only: the
        // changeable form is all zero after the page code and length.
        private void BuildPage2A(Span<byte> d, int pc)
        {
            d.Clear();
            d[0] = 0x2A;
            d[1] = Page2ASize - 2;
            if (pc == 1)
            {
                return;
            }
            // Bytes 2-3: reads CD-ROM only (no CD-R, CD-E, method 2), writes nothing.
            // Byte 4: reads Mode 2 Form 1 (bit 4) and Form 2 (bit 5) sectors; no audio play, no
            // composite output, no digital ports, no multi-session (a disc image is one session).
            d[4] = 0x30;
            // Byte 5: CD-DA commands supported (bit 0: "Red Book audio can be read using the
            // READ-CD command") and CD-DA stream is accurate (bit 1: an image reads the same
            // bytes every time, so a read of audio can always go on where it stopped); no R-W
            // sub-channel, no C2 pointers (so READ CD sends zero-filled C2 bytes, Table 96), no
            // ISRC, no UPC: an image holds no Q sub-channel.
            d[5] = 0x03;
            // Byte 6: loading mechanism 001b = tray, eject command supported, prevent jumper 0
            // (jumper present: the drive powers up unlocked), lock supported, and the lock state.
            bool locked = pc == 0 && _preventRemoval;
            d[6] = (byte)(0x20 | 0x08 | 0x01 | (locked ? 0x02 : 0x00));
            // Byte 7: no separate volume or mute, no disc present reporting, no slot selection.
            // Bytes 8-9: maximum speed, 706 KB/s, which is 4X (Table 69 gives 176 KB/s for 1X).
            // Bytes 14-15: the current speed, as SET CD SPEED chose it. Not from the standard:
            // the top speed is chosen for this model; data moves at the model's own pace
            // whatever this says.
            d[8] = MaxReadSpeed >> 8;
            d[9] = MaxReadSpeed & 0xFF;
            // Bytes 10-11: number of volume levels 0 (no audio). Bytes 12-13: buffer size 0, no
            // read buffer is modelled.
            d[14] = (byte)(_readSpeed >> 8);
            d[15] = (byte)_readSpeed;
            // Bytes 16-19: no digital audio output format.
        }

        // Medium type of the mode parameter header (Table 59).
        private byte CurrentMediumType()
        {
            if (_medium != null)
            {
                // 01h "120 mm CD-ROM data only", 02h "120 mm CD-DA audio only", 03h "120 mm
                // CD-ROM data and audio combined", from the tracks. Not from the standard: an
                // image does not say its disc size; 120 mm is chosen for this model.
                bool data = false;
                bool audio = false;
                for (int i = 0; i < _tracks.Length; i++)
                {
                    if (_tracks[i].IsAudio)
                    {
                        audio = true;
                    }
                    else
                    {
                        data = true;
                    }
                }
                return data ? (audio ? (byte)0x03 : (byte)0x01) : (byte)0x02;
            }
            // 70h "Door closed, no disc present" or 71h "Door open or no caddy inserted".
            return _trayOpen ? (byte)0x71 : (byte)0x70;
        }

        private byte[]? CurrentPage(int code)
        {
            switch (code)
            {
                case 0x01:
                    return _page01;
                case 0x0D:
                    return _page0D;
                case 0x0E:
                    return _page0E;
                default:
                    return null;
            }
        }

        private static byte[]? ChangeableMask(int code)
        {
            switch (code)
            {
                case 0x01:
                    return ChangeablePage01;
                case 0x0D:
                    return ChangeablePage0D;
                case 0x0E:
                    return ChangeablePage0E;
                default:
                    return null;
            }
        }

        private void ResetModePages()
        {
            DefaultPage01.AsSpan().CopyTo(_page01);
            DefaultPage0D.AsSpan().CopyTo(_page0D);
            DefaultPage0E.AsSpan().CopyTo(_page0E);
        }

        private static bool IsValidErrorRecovery(byte value)
        {
            for (int i = 0; i < ValidErrorRecoveryValues.Length; i++)
            {
                if (ValidErrorRecoveryValues[i] == value)
                {
                    return true;
                }
            }
            return false;
        }

        // CDDA output port channel selection codes (Table 61): 0000b muted, 0001b channel 0,
        // 0010b channel 1, 0011b channels 0 and 1, 0100b channel 2, 1000b channel 3.
        private static bool IsValidChannelSelection(int code)
        {
            return code == 0x0 || code == 0x1 || code == 0x2 || code == 0x3 || code == 0x4 || code == 0x8;
        }
    }
}
