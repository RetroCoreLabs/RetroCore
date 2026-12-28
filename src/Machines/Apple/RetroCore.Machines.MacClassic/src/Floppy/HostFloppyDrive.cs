//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Apple.FDD;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// One drive connector: the disk in it, and the drive status record the Macintosh keeps for it.
    /// </summary>
    /// <remarks>
    /// The record is in the Macintosh's memory and holds the drive queue element, so the File Manager
    /// reads it directly. Every change of the drive is written there at once.
    /// </remarks>
    internal sealed class HostFloppyDrive
    {
        // dsDiskInPlace (Technical Note #272, page 11).
        private const byte DiskAbsent = 0;
        private const byte DiskInserted = 1;
        private const byte DiskUsed = 2;

        // The "-1" and "bit 7" values of the record's bytes.
        private const byte Yes = 0xFF;
        private const byte Protected = 0x80;

        private GuestMemory? _memory;
        private uint _record;
        private byte _diskInPlace;
        private bool _announce;
        private ushort _track;

        /// <summary>
        /// The disk in the drive, or null.
        /// </summary>
        public HostFloppyDisk? Disk { get; private set; }

        /// <summary>
        /// The number the Macintosh knows the drive by; 0 until its driver has opened the drive.
        /// </summary>
        public int DriveNumber { get; private set; }

        /// <summary>
        /// Address of the drive status record in the Macintosh's memory.
        /// </summary>
        public uint Record => _record;

        /// <summary>
        /// The Macintosh's driver opens the drive: fills in its status record.
        /// </summary>
        /// <param name="memory">The Macintosh's memory.</param>
        /// <param name="record">Address of the record, cleared by the caller.</param>
        /// <param name="driveNumber">The drive's number.</param>
        public void Open(GuestMemory memory, uint record, int driveNumber)
        {
            _memory = memory;
            _record = record;
            DriveNumber = driveNumber;
            // The compact Macs this driver serves, Plus and SE, have double-sided 800K drives.
            memory.Write8(record + DiskDriverLayout.StatusInstalled, 1);
            memory.Write8(record + DiskDriverLayout.StatusSides, Yes);
            memory.Write8(record + DiskDriverLayout.StatusNewInterface, Yes);
            WriteDiskState();
        }

        /// <summary>
        /// Forgets the status record, as after a reset. The disk stays in the drive and is a new one to
        /// the Macintosh when it opens the drive again.
        /// </summary>
        public void Close()
        {
            _memory = null;
            _record = 0;
            DriveNumber = 0;
            _track = 0;
            if (Disk != null) MarkInserted();
        }

        /// <summary>
        /// Puts a disk in, in place of the one that was there.
        /// </summary>
        /// <param name="disk">The disk.</param>
        public void Insert(HostFloppyDisk disk)
        {
            Disk = disk;
            MarkInserted();
            WriteDiskState();
        }

        /// <summary>
        /// Takes the disk out.
        /// </summary>
        /// <returns>False when there was none.</returns>
        public bool Remove()
        {
            if (Disk == null) return false;
            Disk = null;
            _diskInPlace = DiskAbsent;
            _announce = false;
            WriteDiskState();
            return true;
        }

        /// <summary>
        /// Notes that the Macintosh has read or written the disk.
        /// </summary>
        /// <param name="block">The last block of the transfer; the head is on its track.</param>
        public void MarkUsed(int block)
        {
            // The start-up code reads the disk it starts from without waiting for an event. An event
            // for that disk afterwards looks like another disk to the System, which then ejects it
            // (measured on the Plus and the SE), so a disk in use is not announced any more.
            _announce = false;
            _diskInPlace = DiskUsed;
            _track = (ushort)TrackOf(block);
            WriteDiskState();
        }

        /// <summary>
        /// Writes what the record says about the disk; needed after a format too.
        /// </summary>
        public void WriteDiskState()
        {
            if (_memory == null) return;
            _memory.Write16(_record + DiskDriverLayout.StatusTrack, _track);
            _memory.Write8(_record + DiskDriverLayout.StatusWriteProtect, Disk != null && Disk.IsWriteProtected ? Protected : (byte)0);
            _memory.Write8(_record + DiskDriverLayout.StatusDiskInPlace, _diskInPlace);
            _memory.Write8(_record + DiskDriverLayout.StatusTwoSidedFormat, Disk != null && Disk.IsTwoSided ? Yes : (byte)0);
        }

        /// <summary>
        /// Whether the Macintosh has to be told about a disk; true once for each disk.
        /// </summary>
        /// <returns>True when a disk-inserted event is due.</returns>
        public bool TakeInsertion()
        {
            if (DriveNumber == 0 || !_announce) return false;
            _announce = false;
            return true;
        }

        private void MarkInserted()
        {
            _diskInPlace = DiskInserted;
            _announce = true;
        }

        // The track a block is on, 0 to 79. An 800K disk has the two sides of a track after each other.
        // An image that is larger than the drive's own formats has no zones that could be looked up.
        private int TrackOf(int block)
        {
            int sides = Disk != null && Disk.IsTwoSided ? 2 : 1;
            if (block >= HostFloppyDisk.BlocksPerSide * sides) return MacGcrCodec.TracksPerSide - 1;
            int track = 0;
            int next = MacGcrCodec.SectorsPerTrack(0) * sides;
            while (block >= next)
            {
                track++;
                next += MacGcrCodec.SectorsPerTrack(track) * sides;
            }
            return track;
        }
    }
}
