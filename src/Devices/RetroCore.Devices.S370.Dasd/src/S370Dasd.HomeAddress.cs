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
    /// Write Home Address, and the special (diagnostic) home address commands of the 3375, 3380 and 3390.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> Write Home Address: GA26-1592-5 page 54 (3830-1), GA26-1617-5 page 54
    /// (3830-2), GA26-1661-9 pages 4-72 to 4-74 (3880), Memorex 3890-2 page 3-66 (3990). Special
    /// home address: GA26-1661-9 pages 4-48 and 4-74 on (27 bytes on a 3375, 28 on a 3380),
    /// Memorex pages 3-76 to 3-79 (28 bytes).</para>
    /// <para><b>Image.</b> The image format keeps CCHH of the home address, not the flag byte, the
    /// skip displacement, the segment or cell number and the physical address. Every track of an
    /// image is a good primary track with no skips, so only a home address that says so can be
    /// written; another one is command reject, invalid argument, as the SVA reference page 73
    /// rejects all but normal home addresses. The special home address is read with zeros in
    /// the fields the image does not keep, which is reference behaviour, no IBM source found.</para>
    /// </remarks>
    public sealed partial class S370Dasd
    {
        /// <summary>Gets a value indicating whether the drive has the special home address (3375 and 3380 on the 3880, 3390 on the 3990).</summary>
        private bool HasSpecialHomeAddress => Is3990 || _profile.DeviceType == 0x3375 || _profile.DeviceType == 0x3380;

        /// <summary>Initial status of Write Home Address: the file mask and the search before it.</summary>
        private S370UnitStatus SelectWriteHomeAddress()
        {
            // GA26-1661-9 page 4-72: chained from a Search Home Address equal on four bytes, but a
            // 3330 "does not require a Search Home Address, only a valid File Mask". GA26-1592-5
            // page 54 (3830-1) asks for the file mask alone; CHOSEN the same for the 2314 and 2841
            // (their manuals describe the home address, no search before the write was found).
            // GA26-1617-5 page 54: 3340 and 3350 need the search. Memorex page 3-66 the same.
            bool searchNeeded = _profile.DeviceType != 0x3330 && !_profile.IsSixByteSense;
            return CheckWrite(S370DasdCommand.WriteHomeAddress, true, !searchNeeded || _anchorHaEqual || DomainAllows(S370DasdCommand.WriteHomeAddress));
        }

        /// <summary>Initial status of the special home address commands.</summary>
        private S370UnitStatus SelectSpecialHomeAddress(byte code)
        {
            if (!InDataDomain())
            {
                // Memorex pages 3-77, 3-79: outside a domain only with diagnostic authorization
                // (file mask bits 5-6 = 10), else command reject message 5. GA26-1661-9 page 4-48:
                // the file mask must permit diagnostic commands (bit 5); it gives no message, 5 is
                // CHOSEN by its meaning.
                bool allowed = Is3990 ? AccessAuthorization == 2 : (_fileMask & 0x04) != 0;
                if (!allowed) return Check(SenseCommandReject, 0, MessageNotPermitted);
            }

            return code == S370DasdCommand.WriteSpecialHomeAddress ? CheckWrite(code, true, true) : S370UnitStatus.None;
        }

        private S370UnitStatus DoReadSpecialHomeAddress(IS370DataPath data, ref long t)
        {
            if (!ToIndex(false, ref t, out S370UnitStatus error)) return error;
            S370DasdTrack track = Track();
            Span<byte> area = stackalloc byte[28];
            area.Clear();
            int flagAt = _profile.DeviceType == 0x3375 ? 18 : 19;
            track.Image.AsSpan(1, 4).CopyTo(area.Slice(flagAt + 1));
            Put(data, area.Slice(0, flagAt + 9));
            t = CellTime(t, track.AppendCell(-1));
            _orient = Orientation.HomeAddress;
            _indexCount = 0;
            DomainCommandDone();
            return CeDe;
        }

        private S370UnitStatus DoWriteHomeAddress(bool special, IS370DataPath data, ref long t)
        {
            int flagAt;
            int size;
            int minimum;
            if (special)
            {
                flagAt = _profile.DeviceType == 0x3375 ? 18 : 19;
                size = flagAt + 9;
                minimum = size;
            }
            else
            {
                // Skip displacement bytes before the flag: 3340 two, 3350 six, others none. Fewer
                // bytes than these are rejected: 3340 three, 3350 seven, 3380 and 3390 all five;
                // else zeros fill up.
                flagAt = _profile.DeviceType == 0x3340 ? 2 : _profile.DeviceType == 0x3350 ? 6 : 0;
                size = flagAt + 5;
                minimum = flagAt > 0 ? flagAt + 1 : Is3990 || _profile.DeviceType == 0x3380 ? 5 : 0;
            }

            Span<byte> area = stackalloc byte[28];
            area.Clear();
            int n = Take(data, area.Slice(0, size));
            if (n < minimum) return Check(SenseCommandReject, 0, MessageCountShort);

            // The flag's low two bits are the track condition and use: 00 a good primary track,
            // the only one an image holds. The bits above: the 3880 makes them itself (page 4-72),
            // a special home address writes them as zero (Memorex page 3-76), the 3830-1 wants
            // bit 5 zero, the 3990 all of them.
            byte flag = area[flagAt];
            int mustBeZero = special || _profile.ControlUnit == S370DasdControlUnit.Ibm3880 ? 0x03 : Is3990 ? 0xFF : 0x07;
            bool invalid = (flag & mustBeZero) != 0;
            for (int i = 0; i < flagAt; i++) invalid |= area[i] != 0;

            // The address must be the track's (GA26-1661-9 page 4-72, Memorex page 3-66); on the
            // 3830, 2314 and 2841 an image cannot hold another one either.
            int cylinder = (area[flagAt + 1] << 8) | area[flagAt + 2];
            int head = (area[flagAt + 3] << 8) | area[flagAt + 4];
            invalid |= cylinder != _cylinder || head != _head;
            if (invalid) return Check(SenseCommandReject, 0, MessageInvalidArgument);

            // Orients on index, writes gap 1 and the home address; the rest of the track is erased
            // (a Write Record 0 chained from it writes it anew).
            _atLocateIndex = false;
            t = CellTime(t, 0);
            S370DasdTrack track = Track();
            byte[] image = new byte[CkdDeviceGeometry.TrackHeaderSize + CkdTrack.EndOfTrackSize];
            track.Image.AsSpan(0, CkdDeviceGeometry.TrackHeaderSize).CopyTo(image);
            image.AsSpan(CkdDeviceGeometry.TrackHeaderSize).Fill(0xFF);
            StoreTrack(image);
            t = CellTime(t, Track().AppendCell(-1));
            _orient = Orientation.HomeAddress;
            _indexCount = 0;
            _formatWritten = true;
            _anchorHaEqual = true;
            DomainRecordDone();
            return CeDe;
        }
    }
}
