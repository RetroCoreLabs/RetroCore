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
    /// The 3880 extra commands (speed matching buffer, dynamic path selection, Read Device
    /// Characteristics) and the path control commands of the 3880 and the 3990.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> IBM 3880 Storage Control Description GA26-1661-9: Define Extent pages
    /// 4-23 to 4-25, Locate Record pages 4-26 to 4-32, Suspend Multipath Reconnection page 4-19,
    /// Set Path Group ID pages 4-20 to 4-22, Sense Path Group ID pages 4-60 and 4-61, Device
    /// Reserve page 4-65, Unconditional Reserve pages 4-66 and 4-67, Device Release page 4-68,
    /// Read Device Characteristics pages 4-69 to 4-71 (Figure 4-4, read from the page image),
    /// Write Update Data page 4-85, Write Update Key and Data page 4-86, Write CKD Next Track page
    /// 4-87; 3380 sense chapter 12 (command reject page 12-1, file protected and no record found
    /// page 12-4, intent violation page 12-5, format 0 messages page 12-12). 3990: StorageTek 9500
    /// SVA Reference MP4005C pages 67-78 for the path control commands.</para>
    /// <para><b>One channel.</b> The drive sits on one channel path, so a path group never has a
    /// second member and a reservation is always to "this channel".</para>
    /// </remarks>
    public sealed partial class S370Dasd
    {
        // Locate Record operation codes (byte 0 bits 4-7, GA26-1661-9 page 4-27); LocateNone = no domain.
        private const int LocateNone = -1;
        private const int LocateOrient = 0x0;
        private const int LocateWriteData = 0x1;
        private const int LocateFormatWrite = 0x3;
        private const int LocateReadData = 0x6;
        private const int LocateWriteTrack = 0xB;

        // GA26-1661-9 page 12-5: sense byte 2 bit 4, intent violation.
        private const byte Sense2IntentViolation = 0x08;

        // Path state (one channel path).
        private readonly byte[] _pathGroupId = new byte[11];
        private bool _pathGroupIdValid;
        private bool _multipathMode;
        private bool _reserved;

        // Chain position and history.
        private int _chainCommands;
        private bool _firstInChainNow;
        private bool _soleCommandDone;
        private bool _lastAcceptedSuspend;
        private bool _seenSpaceCount;
        private bool _seenReadIpl;

        // Define Extent (GA26-1661-9 page 4-23).
        private bool _extentDefined;
        private int _extentBeginCylinder;
        private int _extentBeginHead;
        private int _extentEndCylinder;
        private int _extentEndHead;
        private int _blockSize;
        private int _transferLengthRetained;

        // Locate Record domain (GA26-1661-9 page 4-26).
        private int _lrOp = LocateNone;
        private int _lrRemaining;
        private int _lrTotal;
        private int _lrLength;
        private byte _lrLastCode;
        private bool _lrPrevious;
        private bool _lrHomeAddress;
        private bool _lrSearchPending;
        private readonly byte[] _lrArgument = new byte[5];

        // Endings and Space Count on a 3990.
        private bool _endAtBuffer;
        private bool _spacePastEnd;

        /// <summary>Gets the format 0 message for an invalid command: 0 on a 3380 (GA26-1661-9 page 12-12), else 1 (GA26-1592-5 Figure 26, SVA reference page 28).</summary>
        private int InvalidCommandMessage => _profile.Layout == S370DasdLayoutRule.Ibm3380 ? 0 : MessageInvalidCommand;

        /// <summary>Gets a value indicating whether Read Device Characteristics exists on this 3880 (page 4-69, Figure 4-4).</summary>
        private bool Has3880Characteristics => _profile.ControlUnit == S370DasdControlUnit.Ibm3880 && _profile.DeviceType == 0x3380 && (_profile.ExtendedAttachment || _profile.SpeedMatchingBuffer);

        private bool HasPathCommands => _profile.ControlUnit == S370DasdControlUnit.Ibm3990 || (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 && _profile.DynamicPathSelection);

        private bool HasLocateCommands => Is3990 || (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 && _profile.SpeedMatchingBuffer);

        /// <summary>
        /// Initial status of the extra commands, and the Locate Record domain rule for every
        /// command. Returns false when the ordinary path in Select goes on.
        /// </summary>
        private bool TrySelectExtended(byte code, bool firstInChain, out S370UnitStatus status)
        {
            status = S370UnitStatus.None;
            _firstInChainNow = firstInChain;
            if (_soleCommandDone)
            {
                // GA26-1661-9 pages 4-20 and 4-60: Set / Sense Path Group ID "must be the only
                // command in the chain"; SVA reference page 74: "the command that follows it is
                // rejected ... format 0, message 2". The 3880 gives no message; 2 is CHOSEN.
                status = Reject(MessageInvalidSequence);
                return true;
            }

            if (InDataDomain() && !ConformsToDomain(code))
            {
                // GA26-1661-9 page 12-1: command reject for "A command ... in the domain of a
                // Locate Record command that does not conform with the operation parameter".
                // No message is given; 2 (invalid command sequence, page 12-12) is CHOSEN.
                // 3990: Memorex 3890-2 page 3-13, "rejected with Unit Check ending status ...
                // Command Reject with Format 0, Message 2".
                status = Is3990 ? Check(SenseCommandReject, 0, MessageInvalidSequence) : Reject(MessageInvalidSequence);
                _lrOp = LocateNone;
                _lrSearchPending = false;
                return true;
            }

            if (Is3990 && Rejected3990(code, out status)) return true;

            if (InDataDomain())
            {
                _lrLastCode = (byte)(code & 0x7F);
                if (Is3990)
                {
                    // The full code, as the 3990 rules tell multitrack forms apart.
                    byte plain = (byte)(code & 0x7F);
                    _lrLastCode = plain == S370DasdCommand.ReadHomeAddress || plain == S370DasdCommand.ReadSpecialHomeAddress ? plain : code;
                }
                else if (code == S370DasdCommand.WriteUpdateData || code == S370DasdCommand.WriteUpdateKeyAndData || code == S370DasdCommand.WriteCkdNextTrack)
                {
                    _lrLastCode = code;
                }
            }

            switch (code)
            {
                case S370DasdCommand.SetPathGroupId:
                case S370DasdCommand.SensePathGroupId:
                case S370DasdCommand.SuspendMultipathReconnection:
                    if (!HasPathCommands)
                    {
                        // GA26-1661-9 page 12-1: command reject for "Issuing a Set Path Group ID or
                        // Sense Path Group ID command to a device that does not have the dynamic
                        // path selection function"; page 4-19 the same validity for Suspend.
                        status = Reject(InvalidCommandMessage);
                        return true;
                    }

                    if (code != S370DasdCommand.SuspendMultipathReconnection && !firstInChain && !SenseAfterSuspend(code))
                    {
                        status = Reject(MessageInvalidSequence);
                        return true;
                    }

                    // Privileged: "executed without testing the status of the addressed device"
                    // (pages 4-20, 4-60), so no volume is needed.
                    return true;

                case S370DasdCommand.DeviceReserve:
                case S370DasdCommand.DeviceRelease:
                case S370DasdCommand.UnconditionalReserve:
                    if (_profile.ControlUnit == S370DasdControlUnit.Ibm3830Model2 && code == S370DasdCommand.UnconditionalReserve)
                    {
                        // GA26-1617-5 page 51: with the 3350, "valid only for multichannel
                        // interfaces"; this drive is on one channel, so it is command reject as
                        // Device Reserve is.
                        status = Reject(0);
                        return true;
                    }

                    if (_profile.ControlUnit != S370DasdControlUnit.Ibm3880 && _profile.ControlUnit != S370DasdControlUnit.Ibm3990)
                    {
                        // 3830, 2314, 2841: Reserve and Release in Select (A26-3599-4 page 48 and
                        // GA26-5988-7: the Two-Channel Switch); Unconditional Reserve is not in their tables.
                        return false;
                    }

                    status = SelectReserve(code, firstInChain);
                    return true;

                case S370DasdCommand.DefineExtent:
                case S370DasdCommand.LocateRecord:
                case S370DasdCommand.LocateRecordExtended:
                case S370DasdCommand.WriteUpdateData:
                case S370DasdCommand.WriteUpdateKeyAndData:
                case S370DasdCommand.WriteCkdNextTrack:
                    if (!HasLocateCommands || (code == S370DasdCommand.LocateRecordExtended && !Is3990))
                    {
                        // Pages 4-23, 4-26, 4-85 to 4-87: valid only with the speed matching buffer.
                        status = Reject(InvalidCommandMessage);
                        return true;
                    }

                    if (code == S370DasdCommand.DefineExtent && (_extentDefined || _fileMaskSet || _seenSpaceCount || (Is3990 && _seenReadIpl)))
                    {
                        // Page 4-23: "must not be preceded by another Define Extent, Set File Mask,
                        // or Space Count command in the same chain". Message 2 CHOSEN (page 12-12 meaning).
                        // 3990: Memorex 3890-2 page 3-5 the same, message 2; after Read IPL too:
                        // reference behaviour, no IBM source found.
                        status = Is3990 ? Check(SenseCommandReject, 0, MessageInvalidSequence) : Reject(MessageInvalidSequence);
                        return true;
                    }

                    if ((code == S370DasdCommand.LocateRecord || code == S370DasdCommand.LocateRecordExtended) && !_extentDefined && !_seenReadIpl)
                    {
                        // Page 4-26: "must be preceded by a Read IPL or Define Extent command in the same chain".
                        // Memorex 3890-2 page 3-21 the same.
                        status = Is3990 ? Check(SenseCommandReject, 0, MessageInvalidSequence) : Reject(MessageInvalidSequence);
                        return true;
                    }

                    return false;

                case S370DasdCommand.ResetAllegiance:
                case S370DasdCommand.SenseSubsystemStatus:
                case S370DasdCommand.SetSubsystemMode:
                    if (!Is3990) return false;

                    // Accepted when the device is not ready (Memorex 3890-2 pages 3-38, 3-45).
                    status = SelectSubsystem(code);
                    return true;
            }

            return false;
        }

        /// <summary>SVA reference page 76: on a 3990, Sense Path Group ID may be chained directly from a Suspend Multipath Reconnection that was the first CCW.</summary>
        private bool SenseAfterSuspend(byte code) => code == S370DasdCommand.SensePathGroupId && _profile.ControlUnit == S370DasdControlUnit.Ibm3990 && _chainCommands == 2 && _lastAcceptedSuspend;

        private S370UnitStatus SelectReserve(byte code, bool firstInChain)
        {
            if (_profile.ControlUnit == S370DasdControlUnit.Ibm3990)
            {
                // SVA reference page 67 (Reserve): "preceded in the channel program by any other
                // command" -> format 0 message 2; page 68 (Release): preceded by Define Extent,
                // Space Count, Set File Mask or Read IPL -> message 2; page 70 (Unconditional
                // Reserve): preceded by any other command -> message 2.
                if (code != S370DasdCommand.DeviceRelease && !firstInChain) return Reject(MessageInvalidSequence);
                if (code == S370DasdCommand.DeviceRelease && (_extentDefined || _seenSpaceCount || _fileMaskSet || _seenReadIpl)) return Reject(MessageInvalidSequence);
                return S370UnitStatus.None;
            }

            // 3880: pages 4-65 and 4-68, Reserve and Release "cannot be preceded by a Set File
            // Mask or Space Count command in the same chain"; message not given, 2 CHOSEN.
            // Unconditional Reserve (page 4-66) is checked at execution: its rejection comes
            // "with channel end, device end, and unit check status".
            if (code != S370DasdCommand.UnconditionalReserve && (_fileMaskSet || _seenSpaceCount)) return Reject(MessageInvalidSequence);
            return S370UnitStatus.None;
        }

        private S370UnitStatus RunExtended(byte code, IS370DataPath data, ref long t)
        {
            _lastAcceptedSuspend = false;
            switch (code)
            {
                case S370DasdCommand.SetPathGroupId: return DoSetPathGroupId(data);
                case S370DasdCommand.SensePathGroupId: return DoSensePathGroupId(data);
                case S370DasdCommand.SuspendMultipathReconnection:
                    // GA26-1661-9 page 4-19 / SVA reference page 78: no effect on reservations or
                    // path groups; on one path there is nothing to restrict.
                    _lastAcceptedSuspend = _chainCommands == 1;
                    return CeDe;
                case S370DasdCommand.DeviceReserve:
                case S370DasdCommand.UnconditionalReserve:
                    if (code == S370DasdCommand.UnconditionalReserve && !_firstInChainNow)
                    {
                        // GA26-1661-9 page 4-66: "must be the first command in a chain or the
                        // command is rejected with channel end, device end, and unit check".
                        return Check(SenseCommandReject, 0, MessageInvalidSequence);
                    }

                    // Pages 4-65, 4-66 / SVA reference pages 67, 69: reserve to this channel, then
                    // the sense bytes (24 on the 3880, 32 on the 3990); orientation is reset.
                    // CHOSEN: the bytes are those a Sense would give at this point.
                    _reserved = true;
                    _orient = Orientation.Lost;
                    return DoSense(data);
                case S370DasdCommand.DeviceRelease:
                    _reserved = false;
                    _orient = Orientation.Lost;
                    return DoSense(data);
                case S370DasdCommand.DefineExtent: return Is3990 ? DoDefineExtent3990(data) : DoDefineExtent(data);
                case S370DasdCommand.LocateRecord: return Is3990 ? DoLocateRecord3990(false, data, ref t) : DoLocateRecord(data, ref t);
                case S370DasdCommand.LocateRecordExtended: return DoLocateRecord3990(true, data, ref t);
                case S370DasdCommand.ReadTrack: return DoReadTrack(data, ref t);
                case S370DasdCommand.ReadSpecialHomeAddress: return DoReadSpecialHomeAddress(data, ref t);
                case S370DasdCommand.WriteSpecialHomeAddress: return DoWriteHomeAddress(true, data, ref t);
                case S370DasdCommand.WriteHomeAddress: return DoWriteHomeAddress(false, data, ref t);
                case S370DasdCommand.ResetAllegiance: return DoResetAllegiance(data);
                case S370DasdCommand.SenseSubsystemStatus: return DoSenseSubsystemStatus(data);
                case S370DasdCommand.SetSubsystemMode: return DoSetSubsystemMode(data);
                case S370DasdCommand.ReadConfigurationData: return DoReadConfigurationData(data);
                case S370DasdCommand.DiagnosticControl: return DoDiagnosticControl(data);
                case S370DasdCommand.DiagnosticSenseRead: return DoDiagnosticSenseRead(data);
                case S370DasdCommand.WriteUpdateData: return DoWriteUpdate(false, data, ref t);
                case S370DasdCommand.WriteUpdateKeyAndData: return DoWriteUpdate(true, data, ref t);
                default: return DoWriteCkdNextTrack(data, ref t);
            }
        }

        // ---------------------------------------------------------------- path groups

        private S370UnitStatus DoSetPathGroupId(IS370DataPath data)
        {
            Span<byte> arg = stackalloc byte[12];
            int n = Take(data, arg);
            _soleCommandDone = true;
            if (n < 12)
            {
                // SVA reference page 74: fewer than 12 bytes, message 3 (the 3880 page gives none; CHOSEN the same).
                return Check(SenseCommandReject, 0, MessageCountShort);
            }

            // GA26-1661-9 pages 4-21 and 4-22 / SVA reference pages 74-75: bits 3-7 zero, bits 1-2
            // not 11, ID not all zero, an ID already set on this channel must be the same, and (SVA)
            // the mode bit must stay the same. Message 4 (SVA reference page 74; CHOSEN for the 3880).
            byte control = arg[0];
            bool zero = true;
            for (int i = 1; i < 12; i++)
            {
                if (arg[i] != 0) zero = false;
            }

            bool invalid = (control & 0x1F) != 0 || (control & 0x60) == 0x60 || zero;
            if (!invalid && _pathGroupIdValid)
            {
                for (int i = 0; i < 11; i++)
                {
                    if (_pathGroupId[i] != arg[i + 1]) invalid = true;
                }

                if (_profile.ControlUnit == S370DasdControlUnit.Ibm3990 && _multipathMode != ((control & 0x80) != 0)) invalid = true;
            }

            if (invalid) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Establish, disband and resign (bits 1-2) only change group membership; with one
            // channel path no group with another path can form, so the device stays "not grouped"
            // (page 4-61 path state 10) whichever is asked.
            arg.Slice(1, 11).CopyTo(_pathGroupId);
            _pathGroupIdValid = true;
            _multipathMode = (control & 0x80) != 0;
            return CeDe;
        }

        private S370UnitStatus DoSensePathGroupId(IS370DataPath data)
        {
            // GA26-1661-9 page 4-61 / SVA reference Table 2-43 page 77: byte 0 bits 0-1 00 = no
            // Set Path Group ID since reset, 10 = valid ID, device not grouped; bits 2-3 00 = not
            // reserved, 11 = reserved to this channel; bit 4 the path mode. Bytes 1-11 the ID.
            Span<byte> answer = stackalloc byte[12];
            answer.Clear();
            answer[0] = (byte)((_pathGroupIdValid ? 0x80 : 0) | (_reserved ? 0x30 : 0) | (_multipathMode ? 0x08 : 0));
            if (_pathGroupIdValid) _pathGroupId.AsSpan().CopyTo(answer.Slice(1));
            Put(data, answer);
            _soleCommandDone = true;
            return CeDe;
        }

        private void ResetPaths()
        {
            Array.Clear(_pathGroupId);
            _pathGroupIdValid = false;
            _multipathMode = false;
            _reserved = false;
        }

        // ---------------------------------------------------------------- Read Device Characteristics (3880)

        /// <summary>
        /// GA26-1661-9 Figure 4-4 (pages 4-70 and 4-71), column "3380 A04 AA4/B04": byte 2 is 03
        /// without and C3 with the speed matching buffer; bytes 42 and 44-45 are zero for this
        /// column. Page 4-69 says the command is supported only with the Extended Attachment or
        /// Feature 3005, while the figure gives the speed matching buffer value C3; both are taken.
        /// </summary>
        private byte[] Characteristics3380()
        {
            byte[] b = new byte[64];
            b[0] = 0x38; b[1] = 0x80;
            b[2] = _profile.SpeedMatchingBuffer ? (byte)0xC3 : (byte)0x03;
            b[3] = 0x33; b[4] = 0x80;
            b[5] = 0x02;                               // device model
            b[10] = 0x20;                              // device class code
            b[11] = 0x0E;                              // device type code
            b[12] = 0x03; b[13] = 0x75;                // primary cylinders 885
            b[14] = 0x00; b[15] = 0x0F;                // tracks per cylinder
            b[16] = 0xDE;                              // sectors
            b[17] = 0x00; b[18] = 0xBB; b[19] = 0x60;  // track length
            b[20] = 0x04; b[21] = 0x40;                // HA and R0
            b[22] = 0x01; b[23] = 0x20;                // formula code, factor 1
            b[24] = 0x01; b[25] = 0xEC;                // factor 2
            b[26] = 0x00; b[27] = 0xEC;                // factor 3
            b[28] = 0x03; b[29] = 0x75;                // first alternate cylinder
            b[30] = 0x00; b[31] = 0x0F;
            b[32] = 0x03; b[33] = 0x76;                // first diagnostic cylinder
            b[34] = 0x00; b[35] = 0x0F;
            b[36] = 0xFF; b[37] = 0xFD;                // first device support cylinder
            b[38] = 0x00; b[39] = 0x0F;
            b[40] = 0x14;                              // MDR record id
            b[41] = 0x0E;                              // OBR record id
            return b;
        }

        // ---------------------------------------------------------------- Define Extent

        private S370UnitStatus DoDefineExtent(IS370DataPath data)
        {
            Span<byte> p = stackalloc byte[16];
            p.Clear();
            int n = Take(data, p);

            // Page 4-23: "Invalid parameters cause the command to be terminated with channel end,
            // device end, and unit check status"; page 12-1: command reject for "An invalid or
            // incomplete argument transferred by a control command". Messages 3 and 4 by their
            // meaning on page 12-12 (the command page names none).
            if (n < 16) return Check(SenseCommandReject, 0, MessageCountShort);
            byte mask = p[0];
            if ((mask & 0x20) != 0 || (mask & 0x02) != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            // Bit 5 (page 4-24) permits the diagnostic commands and access to the CE and SA tracks.
            // The image holds no such tracks, so an extent on them has invalid addresses below.
            if ((p[1] & 0xC0) != 0xC0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (p[4] != 0 || p[5] != 0 || p[6] != 0 || p[7] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            int bc = (p[8] << 8) | p[9];
            int bh = (p[10] << 8) | p[11];
            int ec = (p[12] << 8) | p[13];
            int eh = (p[14] << 8) | p[15];

            // Page 4-25: CCHH "must contain valid addresses or the command is rejected"; the end
            // cylinder FFFD on a 3380 A04/AA4/B04 "is interpreted as a large positive value".
            bool endLarge = ec == 0xFFFD && _profile.DeviceType == 0x3380;
            if (!ValidTrack(bc, bh) || (!endLarge && !ValidTrack(ec, eh)) || (endLarge && eh >= _image!.Heads))
            {
                return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            int endCylinder = endLarge ? int.MaxValue : ec;
            if (endCylinder < bc || (endCylinder == bc && eh < bh))
            {
                // CHOSEN: an end before the beginning is invalid (the 3880 page does not say; the
                // Memorex 3890-2 reference page 3-9 requires end >= beginning).
                return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            // Bits 0-1 and 3-4 act as the file mask (page 4-24, same coding as Set File Mask);
            // bit 7 PCI fetch mode changes nothing without data checks.
            _fileMask = (byte)(mask & 0xDD);
            _fileMaskSet = true;
            _blockSize = (p[2] << 8) | p[3];
            _extentDefined = true;
            _extentBeginCylinder = bc;
            _extentBeginHead = bh;
            _extentEndCylinder = endCylinder;
            _extentEndHead = eh;
            _indexCount = 0;
            return CeDe;
        }

        private bool ValidTrack(int cylinder, int head) => cylinder < _image!.Cylinders && head < _image.Heads;

        /// <summary>True when no extent is defined or the track is inside it.</summary>
        private bool InExtent(int cylinder, int head)
        {
            if (!_extentDefined) return true;
            long at = ((long)cylinder << 16) | (uint)head;
            long begin = ((long)_extentBeginCylinder << 16) | (uint)_extentBeginHead;
            long end = ((long)_extentEndCylinder << 16) | (uint)_extentEndHead;
            return at >= begin && at <= end;
        }

        // ---------------------------------------------------------------- Locate Record

        private S370UnitStatus DoLocateRecord(IS370DataPath data, ref long t)
        {
            Span<byte> p = stackalloc byte[16];
            p.Clear();
            int n = Take(data, p);
            if (n < 16) return Check(SenseCommandReject, 0, MessageCountShort);

            // Page 4-27: bits 2-3 zero, operation code one of five; bit 0 (previous) only with
            // Orient and Read Data and not with bit 1; bit 1 (home address) only with Orient,
            // Format Write and Read Data (page 4-30: and zero for Write Track). Otherwise
            // "channel end, device end, and unit check"; message 4 by meaning (page 12-12).
            int op = p[0] & 0x0F;
            bool previous = (p[0] & 0x80) != 0;
            bool homeAddress = (p[0] & 0x40) != 0;
            bool opValid = op == LocateOrient || op == LocateWriteData || op == LocateFormatWrite || op == LocateReadData || op == LocateWriteTrack;
            if ((p[0] & 0x30) != 0 || !opValid) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (previous && (homeAddress || (op != LocateOrient && op != LocateReadData))) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (homeAddress && op != LocateOrient && op != LocateFormatWrite && op != LocateReadData) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Page 4-30 byte 1, byte 2; page 4-31 byte 3; page 4-28 Orient: bytes 3, 14, 15 zero.
            int tlf = (p[14] << 8) | p[15];
            bool tlfGiven = (p[1] & 0x80) != 0;
            if ((p[1] & 0x7F) != 0 || (tlfGiven && tlf == 0) || (!tlfGiven && tlf != 0) || p[2] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (op == LocateOrient ? (p[3] != 0 || tlf != 0) : p[3] == 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            int cylinder = (p[4] << 8) | p[5];
            int head = (p[6] << 8) | p[7];
            if (!ValidTrack(cylinder, head)) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (!InExtent(cylinder, head))
            {
                // Page 4-31: "The seek address must be within the extent"; page 12-4 file protected.
                return Check(0, SenseFileProtected, 0);
            }

            // Page 12-1: command reject when "The operation specified by a Locate Record command is
            // inhibited by the file mask" (mask bits 0-1, page 4-24). No message is given; 0 CHOSEN,
            // as for a Write against the Set File Mask.
            int write = _fileMask >> 6;
            bool inhibited = (op == LocateWriteData && write == 1)
                || ((op == LocateFormatWrite || op == LocateWriteTrack) && (write == 1 || write == 2))
                || (op == LocateFormatWrite && homeAddress && write == 0);
            if (inhibited) return Check(SenseCommandReject, 0, 0);

            int sector = p[13];
            if (op != LocateWriteTrack && sector != 0xFF && sector >= _profile.Sectors)
            {
                // CHOSEN from the Memorex 3890-2 reference page 3-12 (a 3990-compatible's form):
                // a sector number not valid for the device is message 4.
                return Check(SenseCommandReject, 0, MessageInvalidArgument);
            }

            // Access motion to the seek address, then the internal set sector (page 4-31; the
            // "adjusted" amount is not given, so the sector start is used as Set Sector does).
            // Write Track "executes an internal set sector zero" (page 4-30). Sector FF: no
            // positioning (CHOSEN from the Memorex 3890-2 reference page 3-12).
            _deferredCylinder = -1;
            MoveTo(cylinder, ref t);
            SelectTrack(cylinder, head);
            if (op == LocateWriteTrack) t = CellTime(t, 0);
            else if (sector != 0xFF) t = CellTime(t, _profile.SectorCell(sector));

            _orient = Orientation.Lost;
            _indexCount = 0;
            if (tlfGiven) _transferLengthRetained = tlf;
            _lrLength = _transferLengthRetained != 0 ? _transferLengthRetained : _blockSize;
            _lrOp = op;
            _lrTotal = p[3];
            _lrRemaining = op == LocateOrient ? 0 : p[3];
            _lrLastCode = 0;
            _lrPrevious = previous;
            _lrHomeAddress = homeAddress;
            p.Slice(8, 5).CopyTo(_lrArgument);
            _lrSearchPending = true;

            // Page 4-26: channel end after the parameters, device end when ready for the next
            // command. CHOSEN: one ending carrying both at the end of the positioning; the
            // channel chains only after device end, so a chained program sees the same.
            return CeDe;
        }

        private bool InDataDomain() => _lrOp != LocateNone && _lrOp != LocateOrient && _lrRemaining > 0;

        /// <summary>True when the chain is inside a Locate Record domain whose rules admit this command (checked in Select).</summary>
        private bool DomainAllows(byte code) => InDataDomain();

        /// <summary>The command sequence each operation code allows (GA26-1661-9 pages 4-28 to 4-30).</summary>
        private bool ConformsToDomain(byte code)
        {
            if (Is3990) return ConformsToDomain3990(code);
            byte plain = (byte)(code & 0x7F);
            bool first = _lrLastCode == 0;
            switch (_lrOp)
            {
                case LocateWriteData:
                    // Page 4-28: count 1: Write Data, Write Key and Data, Write Update Data or Write
                    // Update Key and Data; count n > 1: n Write Update Data or n Write Update Key and Data.
                    if (first)
                    {
                        if (code == S370DasdCommand.WriteUpdateData || code == S370DasdCommand.WriteUpdateKeyAndData) return true;
                        return _lrTotal == 1 && (code == S370DasdCommand.WriteData || code == S370DasdCommand.WriteKeyAndData);
                    }

                    return code == _lrLastCode;

                case LocateFormatWrite:
                    // Page 4-29: bit 1 = 1 starts with Write HA or Write R0, bit 1 = 0 with Write
                    // CKD; Write HA -> Write R0 -> Write CKD; Write CKD and Write CKD Next Track
                    // -> Write CKD or Write CKD Next Track.
                    if (first) return _lrHomeAddress ? code == S370DasdCommand.WriteHomeAddress || code == S370DasdCommand.WriteRecord0 : code == S370DasdCommand.WriteCkd;
                    if (_lrLastCode == S370DasdCommand.WriteHomeAddress) return code == S370DasdCommand.WriteRecord0;
                    return code == S370DasdCommand.WriteCkd || code == S370DasdCommand.WriteCkdNextTrack;

                case LocateReadData:
                    // Page 4-29: read commands, not Read Multiple CKD, Read Sector, Read Special HA
                    // or Read IPL. CHOSEN: "read type commands" are the Read group of Figure 4-1.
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

                default:
                    // Write Track, pages 4-29 and 4-30: Write Data on R0, then format writes; the
                    // last may be Erase.
                    if (first) return code == S370DasdCommand.WriteData;
                    return code == S370DasdCommand.WriteCkd || (code == S370DasdCommand.Erase && _lrRemaining == 1);
            }
        }

        /// <summary>The commands that carry out a pending Locate Record search (page 4-28 note).</summary>
        private static bool UsesLocateSearch(byte code)
        {
            switch (code)
            {
                case S370DasdCommand.SetSector:
                case S370DasdCommand.ReadSector:
                case S370DasdCommand.ReadIpl:
                    return false;
                default:
                    return NeedsTrack(code) || code == S370DasdCommand.WriteUpdateData || code == S370DasdCommand.WriteUpdateKeyAndData;
            }
        }

        /// <summary>
        /// The Locate Record search: count fields (with R0) for CCHHR, or the home address for
        /// CCHH (bit 1), or R0's ID for Write Track. No match: no record found (page 12-4).
        /// </summary>
        private bool DoLocateSearch(ref long t, out S370UnitStatus error)
        {
            _lrSearchPending = false;
            error = S370UnitStatus.None;
            if (Is3990 && _lrOrientation == OrientIndex)
            {
                // Memorex 3890-2 page 3-13: "the device positions to Index and no Search
                // operation is performed".
                t = CellTime(t, 0);
                _atLocateIndex = true;
                return true;
            }

            S370DasdTrack track = Track();
            if (_lrHomeAddress || _lrOp == LocateWriteTrack)
            {
                t = CellTime(t, 0);
                if (_lrHomeAddress)
                {
                    if (Compare(track.Image.AsSpan(1, 4), _lrArgument.AsSpan(0, 4)) != 0) return NotFound(ref t, out error);
                    t = CellTime(t, track.AppendCell(-1));
                    _orient = Orientation.HomeAddress;
                    return true;
                }

                // Page 4-30: "orient to home address, search ID equal on record zero".
                Span<byte> id0 = stackalloc byte[5];
                if (track.Count != 0) track.CopyCount(0, id0);
                if (track.Count == 0 || Compare(id0, _lrArgument) != 0) return NotFound(ref t, out error);
                t = CellTime(t, track.CountEndCell(0));
                SetOrient(Orientation.Count, 0);
                return true;
            }

            // CHOSEN: the search looks at every count on the track once, starting with the first
            // one ahead of the head (the 3880 page does not say how far it goes; the Memorex
            // 3890-2 reference page 3-13 says "until all record IDs on the track have been processed").
            int start = FirstRecordAhead(track, t, true);
            if (start < 0) start = 0;
            Span<byte> id = stackalloc byte[5];
            for (int i = 0; i < track.Count; i++)
            {
                int k = (start + i) % track.Count;

                // The record ID without the image's overflow flag bit (S370DasdTrack.CopyCount).
                track.CopyCount(k, id);
                if (Compare(id, _lrArgument) != 0) continue;
                t = CellTime(t, track.CountEndCell(k));
                if (_lrPrevious)
                {
                    // Page 4-27: with "previous" the key and data of the found record are not processed.
                    t = CellTime(t, track.DataEndCell(k));
                    SetOrient(Orientation.Data, k);
                }
                else
                {
                    SetOrient(Orientation.Count, k);
                }

                return true;
            }

            return NotFound(ref t, out error);
        }

        private bool NotFound(ref long t, out S370UnitStatus error)
        {
            t += _profile.RevolutionNanoseconds;
            _lrOp = LocateNone;
            error = Check(0, SenseNoRecordFound, 0);
            return false;
        }

        /// <summary>Head switch in a domain: next head, or head 0 of the next cylinder, inside the extent (pages 4-25, 4-85).</summary>
        private bool NextTrackInExtent(ref long t, out S370UnitStatus error)
        {
            int cylinder = _cylinder;
            int head = _head + 1;
            if (head >= _image!.Heads)
            {
                cylinder++;
                head = 0;
            }

            if (cylinder >= _image.Cylinders || !InExtent(cylinder, head))
            {
                // Page 12-4: "A Locate Record operation attempts to exceed the extent boundaries."
                // 3990: SVA reference page 152, byte 3 the records remaining in the domain.
                error = Check(0, SenseFileProtected, 0);
                if (Is3990) _sense[3] = (byte)_lrRemaining;
                return false;
            }

            if (cylinder != _cylinder)
            {
                // The cylinder step takes the seek time of one cylinder.
                MoveTo(cylinder, ref t);
            }

            SelectTrack(cylinder, head);
            _indexCount = 0;
            error = S370UnitStatus.None;
            return true;
        }

        /// <summary>One record of the domain is processed; the domain ends after the count.</summary>
        private void DomainRecordDone()
        {
            if (!InDataDomain()) return;
            _lrRemaining--;
            if (_lrRemaining == 0) _lrOp = LocateNone;
        }

        /// <summary>
        /// A read that moves no data area is done. On a 3990 every data transfer command counts in
        /// the domain (Memorex 3890-2 page 3-12); the 3880 counts records (GA26-1661-9 page 4-31).
        /// </summary>
        private void DomainCommandDone()
        {
            if (Is3990) DomainRecordDone();
        }

        /// <summary>
        /// Intent violation (page 4-28, page 12-5): an update write whose record length differs
        /// from the block size or transfer length factor, or an R0 data area not 8 bytes (Write Track).
        /// </summary>
        private bool CheckIntent(CkdRecord r, bool withKey, out S370UnitStatus status)
        {
            status = S370UnitStatus.None;
            bool bad;
            if (_lrOp == LocateWriteTrack) bad = r.Count.DataLength != 8;
            else if (_lrOp == LocateWriteData) bad = (withKey ? r.Count.KeyLength + r.Count.DataLength : r.Count.DataLength) != _lrLength;
            else return true;
            if (!bad) return true;
            if (Is3990)
            {
                // Memorex 3890-2 pages 3-16, 3-19: Invalid Track Format, the record not updated.
                status = InvalidTrackFormat();
                _lrOp = LocateNone;
                return false;
            }

            status = Check(0, 0, 0);
            _sense[2] = Sense2IntentViolation;
            _lrOp = LocateNone;
            return false;
        }

        private S370UnitStatus IntentViolation()
        {
            if (Is3990)
            {
                // Memorex 3890-2 pages 3-16, 3-68: no record on the next track is No Record Found.
                _lrOp = LocateNone;
                return Check(0, SenseNoRecordFound, 0);
            }

            S370UnitStatus status = Check(0, 0, 0);
            _sense[2] = Sense2IntentViolation;
            _lrOp = LocateNone;
            return status;
        }

        /// <summary>Write Update Data / Key and Data: the first data record found, then each next one (pages 4-85, 4-86).</summary>
        private S370UnitStatus DoWriteUpdate(bool withKey, IS370DataPath data, ref long t)
        {
            S370DasdTrack track = Track();
            if (_orient != Orientation.Count)
            {
                int k = _orientRecord + 1;
                if (_orient != Orientation.Data || k >= track.Count)
                {
                    // At index head switching goes to the next track in the extent; R0 is passed
                    // over and the first data record is written. None there: intent violation
                    // (page 12-5, "a record is not detected after home address").
                    t = CellTime(t, 0);
                    if (!NextTrackInExtent(ref t, out S370UnitStatus error)) return error;
                    track = Track();
                    if (track.Count < 2) return IntentViolation();
                    k = 1;
                }

                t = CellTime(t, track.StartCell(k));
                SetOrient(Orientation.Count, k);
            }

            S370UnitStatus status = DoWriteData(withKey, data, ref t);
            if (InDataDomain()) _endAtBuffer = true;
            return status;
        }

        /// <summary>Write CKD Next Track (page 4-87): switch heads, verify R0, write the record after it.</summary>
        private S370UnitStatus DoWriteCkdNextTrack(IS370DataPath data, ref long t)
        {
            int cylinder = _cylinder;
            int head = _head + 1;
            if (head >= _image!.Heads)
            {
                cylinder++;
                head = 0;
            }

            if (cylinder >= _image.Cylinders || !InExtent(cylinder, head))
            {
                // Page 4-87: "Head switching does not occur if the end of the extent ... has been
                // reached"; page 12-4: file protected when "A Locate Record operation attempts to
                // exceed the extent boundaries". 3990: SVA reference page 27 the same.
                _lrOp = LocateNone;
                S370UnitStatus outside = Check(0, SenseFileProtected, 0);
                if (Is3990) _sense[3] = (byte)_lrRemaining;
                return outside;
            }

            if (_formatWritten)
            {
                // The format write before it erases the rest of its track first (page 4-80).
                t = CellTime(t, 0);
                _formatWritten = false;
            }

            NextTrackInExtent(ref t, out _);
            t = CellTime(t, 0);
            S370DasdTrack track = Track();
            if (track.Count == 0) return IntentViolation();
            S370UnitStatus status = DoWriteCkd(0, false, data, ref t);
            if (InDataDomain()) _endAtBuffer = true;
            return status;
        }

        private void ResetExtendedChain()
        {
            _chainCommands = 0;
            _soleCommandDone = false;
            _seenSpaceCount = false;
            _seenReadIpl = false;
            _extentDefined = false;
            _blockSize = 0;
            _transferLengthRetained = 0;
            _lrOp = LocateNone;
            _lrRemaining = 0;
            _lrSearchPending = false;
            _endAtBuffer = false;
            _spacePastEnd = false;
            _lastAcceptedSuspend = false;
            _seenSeek = false;
            _previousCode = 0;
            _atLocateIndex = false;
        }
    }
}
