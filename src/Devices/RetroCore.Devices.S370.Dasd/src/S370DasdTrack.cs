//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// One track read from the image, with the angular position of every record on it.
    /// </summary>
    /// <remarks>
    /// Record 0 starts at <see cref="S370DasdProfile.Record1Start"/> minus the length of a
    /// standard record 0; every later record starts where the one before it ends
    /// (<see cref="S370DasdProfile.RecordCells"/>). The home address is read at index.
    /// </remarks>
    internal sealed class S370DasdTrack
    {
        private readonly List<CkdRecord> _records = new List<CkdRecord>();
        private readonly List<int> _starts = new List<int>();

        /// <summary>The image format's overflow flag: top bit of the count's first byte (cylinder high).</summary>
        public const byte OverflowBit = 0x80;

        public S370DasdTrack(int cylinder, int head, byte[] image, S370DasdProfile profile)
        {
            Cylinder = cylinder;
            Head = head;
            Image = image;
            Profile = profile;
            Rebuild();
        }

        public int Cylinder { get; }

        public int Head { get; }

        public S370DasdProfile Profile { get; }

        /// <summary>The track image bytes (header, records, end marker).</summary>
        public byte[] Image { get; private set; }

        public int Count => _records.Count;

        /// <summary>The cell after the last record (end of the written part of the track).</summary>
        public int EndCell { get; private set; }

        public CkdRecord Record(int index) => _records[index];

        public int StartCell(int index) => _starts[index];

        public int CountEndCell(int index) => _starts[index] + Profile.CountCells(_records[index].Count.KeyLength);

        public int KeyEndCell(int index) => CountEndCell(index) + Profile.KeyCells(_records[index].Count.KeyLength);

        /// <summary>
        /// Gets whether record <paramref name="index"/> is a segment of an overflow record that
        /// goes on on the next track: flag byte bit 4 (GA26-1592-5 page 67, GA26-1661-9 page 5-3).
        /// </summary>
        /// <remarks>
        /// The CKD image format keeps no flag byte. It stores this one bit as the top bit of the
        /// count's cylinder number, which it can because a drive with record overflow (3330,
        /// 3340, 3350) has far fewer than 32768 cylinders; the count's real cylinder is the rest.
        /// Measured on the TK5 paging volume (a 3350): track 1/6 record 5 has the count
        /// 8001 0006 05 00 0556, and its other 2730 bytes are record 1 of track 1/7.
        /// Only read for a profile with <see cref="S370DasdProfile.RecordOverflow"/>.
        /// </remarks>
        public bool IsOverflowSegment(int index) => Profile.RecordOverflow && (Image[_records[index].CountOffset] & OverflowBit) != 0;

        /// <summary>
        /// Copy the count area of record <paramref name="index"/> as the drive holds it: the
        /// overflow flag (kept in the image in the cylinder's top bit) is not part of the count.
        /// </summary>
        /// <param name="index">Record.</param>
        /// <param name="into">Eight bytes (or five for the record ID alone).</param>
        public void CopyCount(int index, Span<byte> into)
        {
            Image.AsSpan(_records[index].CountOffset, into.Length).CopyTo(into);
            if (Profile.RecordOverflow) into[0] &= unchecked((byte)~OverflowBit);
        }

        public int DataEndCell(int index) => _starts[index] + Profile.RecordCells(_records[index].Count.KeyLength, _records[index].Count.DataLength);

        /// <summary>The cell where a record appended after record <paramref name="after"/> would start (-1 = after the home address).</summary>
        public int AppendCell(int after) => after < 0 ? Record0Start() : DataEndCell(after);

        /// <summary>Replace the image (after a write) and work the positions out again.</summary>
        public void Replace(byte[] image)
        {
            Image = image;
            Rebuild();
        }

        private int Record0Start() => Profile.Record1Start - Profile.RecordCells(0, CkdDeviceGeometry.Record0DataLength);

        private void Rebuild()
        {
            _records.Clear();
            _starts.Clear();
            int cell = Record0Start();
            int i = 0;
            while (CkdTrack.TryGetRecordAt(Image, i, out CkdRecord r))
            {
                _records.Add(r);
                _starts.Add(cell);
                cell += Profile.RecordCells(r.Count.KeyLength, r.Count.DataLength);
                i++;
            }

            EndCell = cell;
        }
    }
}
