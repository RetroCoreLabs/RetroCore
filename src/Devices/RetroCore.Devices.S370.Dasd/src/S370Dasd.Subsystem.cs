//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// The diagnostic commands, and the 3990 subsystem commands Reset Allegiance, Sense Subsystem
    /// Status, Set Subsystem Mode and Read Configuration Data.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> Diagnostic Control: GA26-1661-9 pages 4-91 to 4-93 (3880), SVA
    /// reference pages 48-56 and Memorex 3890-2 pages 3-80 to 3-84 (3990). Diagnostic Sense/Read:
    /// Memorex page 3-78. Reset Allegiance: Memorex page 3-45, SVA reference pages 71-73. Sense
    /// Subsystem Status: SVA reference pages 100-106. Set Subsystem Mode: pages 79-88. Read
    /// Configuration Data: pages 57-64.</para>
    /// <para><b>Cache.</b> The cache and the nonvolatile storage of the 3990 are reported "disabled
    /// for maintenance" (off line), a state the SVA reference pages 103-104 define, so a
    /// program sees a Model 3 whose cache cannot be used.</para>
    /// <para><b>Diagnostic tests.</b> Diagnostic Load, Diagnostic Write and Read Diagnostic Status
    /// 1 (53, 73, 44) run test programs on the control unit's own microprocessor, and Diagnostic
    /// Sense/Read (C4) on a 3880 gives its trace buffer. The tests and the buffer are in no manual
    /// found; the four are command reject, invalid command: reference behaviour, no IBM source found.</para>
    /// </remarks>
    public sealed partial class S370Dasd
    {
        // Diagnostic Control, Inhibit Write: in force on this drive's path.
        private bool _inhibitWrite;
        private bool _controlAfterSearch;

        /// <summary>Gets a value indicating whether Diagnostic Control exists (GA26-1661-9 page 4-91: 3330, 3350, 3380 without the speed matching buffer; every 3990).</summary>
        private bool HasDiagnosticControl => Is3990 || (_profile.ControlUnit == S370DasdControlUnit.Ibm3880 && (_profile.DeviceType == 0x3330 || _profile.DeviceType == 0x3350 || (_profile.DeviceType == 0x3380 && !_profile.SpeedMatchingBuffer)));

        /// <summary>Gets a value indicating whether the command is first in the chain, or directly after a Suspend Multipath Reconnection that was (SVA reference pages 71, 102).</summary>
        private bool FirstOrAfterSuspend => _firstInChainNow || (_chainCommands == 2 && _lastAcceptedSuspend);

        /// <summary>Initial status of the commands of this file.</summary>
        private S370UnitStatus SelectSubsystem(byte code)
        {
            switch (code)
            {
                case S370DasdCommand.DiagnosticControl:
                    _controlAfterSearch = _anchorHaEqual || _anchorIdEqual || _anchorKeyEqual;
                    return S370UnitStatus.None;
                case S370DasdCommand.DiagnosticSenseRead:
                    // Memorex page 3-78: chained directly from Diagnostic Control.
                    return _previousCode == S370DasdCommand.DiagnosticControl ? S370UnitStatus.None : Check(SenseCommandReject, 0, MessageInvalidSequence);
                case S370DasdCommand.SenseSubsystemStatus:
                    // SVA reference page 102: also after Read Device Characteristics or Read Configuration Data.
                    return FirstOrAfterSuspend || _previousCode == S370DasdCommand.ReadDeviceCharacteristics || _previousCode == S370DasdCommand.ReadConfigurationData
                        ? S370UnitStatus.None
                        : Check(SenseCommandReject, 0, MessageInvalidSequence);
                case S370DasdCommand.ReadConfigurationData:
                    return S370UnitStatus.None;
                default:
                    // Reset Allegiance (SVA reference page 71), Set Subsystem Mode (page 80).
                    return FirstOrAfterSuspend ? S370UnitStatus.None : Check(SenseCommandReject, 0, MessageInvalidSequence);
            }
        }

        /// <summary>
        /// Writes cannot be done: a read-only volume on a drive without a write inhibit switch, or
        /// Inhibit Write in force.
        /// </summary>
        /// <remarks>
        /// GA26-1661-9 page 4-92 and Memorex page 3-81: "rejected with channel end, device end, and
        /// unit check ... equipment check and write inhibited". That a read-only volume answers
        /// the same is reference behaviour, no IBM source found. The 2314 and 2841 have no write
        /// inhibited sense bit (A26-3599-4 Figure 23); there equipment check alone is CHOSEN.
        /// </remarks>
        private bool WritesInhibited(out S370UnitStatus status)
        {
            status = S370UnitStatus.None;
            if (_image!.IsWritable && !_inhibitWrite) return false;
            status = Check(SenseEquipmentCheck, _profile.IsSixByteSense ? (byte)0 : SenseWriteInhibited, 0);
            return true;
        }

        // ---------------------------------------------------------------- diagnostics

        private S370UnitStatus DoDiagnosticControl(IS370DataPath data)
        {
            Span<byte> p = stackalloc byte[4];
            p.Clear();
            int n = Take(data, p);
            if (!Is3990)
            {
                // GA26-1661-9 page 4-91: needs a file mask that allows diagnostic commands (bit 5),
                // else channel end, device end, unit check; message 5 CHOSEN by its meaning.
                if ((_fileMask & 0x04) == 0) return Check(SenseCommandReject, 0, MessageNotPermitted);
                if (n < 4) return Check(SenseCommandReject, 0, MessageCountShort);

                // Page 4-92: Locate Data Checks (01) belongs to Feature 3005, not built.
                if (p[0] != 0x02 && p[0] != 0x08) return Check(SenseCommandReject, 0, MessageInvalidArgument);
                return InhibitOrEnable(p);
            }

            // SVA reference pages 50-51, in the order the conditions are given.
            if (n < 4) return Check(SenseCommandReject, 0, MessageCountShort);
            byte sub = p[0];
            bool known = sub == 0x02 || sub == 0x04 || sub == 0x08 || sub == 0x0B || sub == 0x0F || (sub >= 0x10 && sub <= 0x12);

            // 01, 06, 07, 09, 0C, 0D and 13: not supported, message 4. 0A (Prepare Remote Support
            // Access Code) asks the support processor for a code; there is none: message 4 CHOSEN.
            if (!known || p[2] != 0 || p[3] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (_seenSeek && sub != 0x10 && sub != 0x11) return Check(SenseCommandReject, 0, MessageInvalidSequence);
            if (sub != 0x0B && sub != 0x0F && AccessAuthorization == 0) return Check(SenseCommandReject, 0, MessageNotPermitted);
            if ((sub == 0x0B || sub == 0x0F) && !FirstOrAfterSuspend) return Check(SenseCommandReject, 0, MessageInvalidSequence);
            switch (sub)
            {
                case 0x02:
                case 0x08:
                    return InhibitOrEnable(p);
                case 0x04:
                    // Set Guaranteed Path: one path here, so 00 and 01 both name it.
                    return p[1] <= 1 ? CeDe : Check(SenseCommandReject, 0, MessageInvalidArgument);
                case 0x0B:
                    // Diagnostic Initialize Subsystem: 01 sets the cache state to its default (it is
                    // off line and stays so); 00 is message F; others message 4.
                    if (p[1] == 1) return CeDe;
                    return Check(SenseCommandReject, 0, p[1] == 0 ? MessageStateConflict : MessageInvalidArgument);
                case 0x0F:
                    return Check(SenseCommandReject, 0, MessageStateConflict);
                case 0x10:
                    // Media Maintenance Reserve: chained directly from a successful search (page 55).
                    if (p[1] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
                    return _controlAfterSearch ? CeDe : Check(SenseCommandReject, 0, MessageInvalidSequence);
                default:
                    return p[1] == 0 ? CeDe : Check(SenseCommandReject, 0, MessageInvalidArgument);
            }
        }

        private S370UnitStatus InhibitOrEnable(ReadOnlySpan<byte> p)
        {
            if (p[2] != 0 || p[3] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            if (p[0] == 0x08)
            {
                if (p[1] != 0) return Check(SenseCommandReject, 0, MessageInvalidArgument);
                _inhibitWrite = false;
                return CeDe;
            }

            // Modifiers 80 (storage director), 40 (channel path), 20 (device controller): with one
            // path each of them covers this drive. Other drives of the control unit are separate
            // devices here and are not inhibited with it.
            if (p[1] != 0x80 && p[1] != 0x40 && p[1] != 0x20) return Check(SenseCommandReject, 0, MessageInvalidArgument);
            _inhibitWrite = true;
            return CeDe;
        }

        private static S370UnitStatus DoDiagnosticSenseRead(IS370DataPath data)
        {
            // Memorex page 3-78: zeros when the subcommand is not 01, 06, 07 or 0D (none of which
            // is accepted here); at most 6656 bytes.
            for (int i = 0; i < 6656; i++)
            {
                if (!data.TryPutByte(0)) break;
            }

            return CeDe;
        }

        // ---------------------------------------------------------------- 3990 subsystem

        private S370UnitStatus DoResetAllegiance(IS370DataPath data)
        {
            // Byte 0 bit 0 selection successful, bits 2-3 10 reserved to this channel, bits 4-7 no
            // allegiance was reset; SVA reference page 72: byte 1 bit 2 path group ID supported.
            Span<byte> answer = stackalloc byte[32];
            answer.Clear();
            answer[0] = (byte)(0x80 | (_reserved ? 0x20 : 0));
            answer[1] = 0x20;
            Put(data, answer);
            return CeDe;
        }

        private S370UnitStatus DoSenseSubsystemStatus(IS370DataPath data)
        {
            // Byte 1 the device, byte 4 bit 2 cache and byte 5 bit 3 nonvolatile storage disabled
            // for maintenance; capacities and the subsystem identifier zero (chosen).
            Span<byte> answer = stackalloc byte[40];
            answer.Clear();
            answer[1] = (byte)_profile.PhysicalDrive;
            answer[4] = 0x20;
            answer[5] = 0x10;
            Put(data, answer);

            // Page 102: a command chained from it is message 2.
            _soleCommandDone = true;
            return CeDe;
        }

        private S370UnitStatus DoSetSubsystemMode(IS370DataPath data)
        {
            Span<byte> p = stackalloc byte[2];
            if (Take(data, p) < 2) return Check(SenseCommandReject, 0, MessageCountShort);

            // Pages 79-88: no operation asked is no operation; the cache, fast write and
            // nonvolatile storage operations need a cache that is there: message F, "not in the
            // state required" (page 147, sense byte 0 bit 0).
            return (p[0] & 0xFC) == 0 && (p[1] & 0xE0) == 0 ? CeDe : Check(SenseCommandReject, 0, MessageStateConflict);
        }

        private S370UnitStatus DoReadConfigurationData(IS370DataPath data)
        {
            // SVA reference Tables 2-29 to 2-33: four node descriptors and a qualifier. CHOSEN, as
            // the tables give the SVA's own: maker IBM, plant 00, serial number zeros, the storage
            // control 3990 model E03, interface and subsystem identifiers zero.
            byte model = Characteristics()[5];
            byte size = model == 0x02 ? (byte)0xF1 : model == 0x06 ? (byte)0xF2 : model == 0x0A ? (byte)0xF3 : (byte)0xF9;
            byte[] b = new byte[256];
            bool bUnit = (_profile.PhysicalDrive & 0x1F) > 7;
            Node(b, 0, 0xCC, 0x01, 0x01, 0x00, 0xF3, bUnit ? (byte)0xC2 : (byte)0xC1, size, bUnit ? (byte)0xC3 : (byte)0xF8);
            b[31] = (byte)_profile.PhysicalDrive;
            Node(b, 32, 0xCC, 0x00, 0x00, 0x00, 0xF3, 0xC1, 0xE7, 0xF8);
            Node(b, 64, 0xD4, 0x02, 0x00, 0x00, 0xF9, 0xC5, 0xF0, 0xF3);
            Node(b, 96, 0xF0, 0x00, 0x00, 0x01, 0xF9, 0xF0, 0xF0, 0xF0);
            b[224] = 0x80;
            b[228] = 0xFA;
            b[230] = 0x59;
            b[234] = 0xC0;
            b[235] = (byte)_profile.PhysicalDrive;
            b[236] = (byte)_profile.PhysicalDrive;
            b[237] = (byte)_profile.PhysicalDrive;
            b[241] = 0x80;
            Put(data, b);
            _orient = Orientation.Lost;
            return CeDe;
        }

        /// <summary>One node descriptor: flags, type, class, level, then the type "  3390" or "  3990", model, maker, plant and serial in EBCDIC.</summary>
        private static void Node(byte[] b, int at, byte flags, byte type, byte classCode, byte level, byte digit, byte m0, byte m1, byte m2)
        {
            b[at] = flags;
            b[at + 1] = type;
            b[at + 2] = classCode;
            b[at + 3] = level;
            b[at + 4] = 0x40;
            b[at + 5] = 0x40;
            b[at + 6] = 0xF3;
            b[at + 7] = digit;
            b[at + 8] = 0xF9;
            b[at + 9] = 0xF0;
            b[at + 10] = m0;
            b[at + 11] = m1;
            b[at + 12] = m2;
            b[at + 13] = 0xC9;
            b[at + 14] = 0xC2;
            b[at + 15] = 0xD4;
            for (int i = 16; i < 30; i++) b[at + i] = 0xF0;
        }
    }
}
